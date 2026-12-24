Imports System.IO
Imports System.IO.Compression
Imports System.Linq
Imports System.Runtime.CompilerServices
Imports System.Security.Cryptography
Imports System.Threading
Imports Xunit

''' <summary>Searches small disk images whose files were written and deleted by real drivers (see make_images.py).</summary>
Public Class RecoveryTests
    Private Shared Function Images(<CallerFilePath> Optional file_ As String = "") As String
        Return Path.Combine(Path.GetDirectoryName(file_), "..", "images")
    End Function

    Private Shared Function Unpack(name As String) As String
        Dim target = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") & ".img")
        Using g As New GZipStream(File.OpenRead(Path.Combine(Images(), name & ".gz")), CompressionMode.Decompress), o = File.Create(target)
            g.CopyTo(o)
        End Using
        Return target
    End Function
    Private Shared Function HashOf(f As FoundFile) As String
        Using s = f.Open()
            Return Convert.ToHexString(SHA256.HashData(s)).ToLowerInvariant()
        End Using
    End Function
    Private Shared Function Wanted(name As String) As String()
        Return File.ReadAllLines(Path.Combine(Images(), "hashes.txt")).Where(Function(l) l.StartsWith(name & " ")).Select(Function(l) l.Split(" "c)(1)).ToArray()
    End Function

    <Theory> <InlineData("ntfs.img", False)> <InlineData("ntfs.img", True)> <InlineData("formatted.img", True)> <InlineData("fat16.img", False)> <InlineData("fat32.img", False)> <InlineData("exfat.img", False)>
    Public Sub EveryFileComesBackExactly(name As String, deep As Boolean)
        Dim image = Unpack(name)
        Try
            Using job As New ScanJob(New ImageSource(image), New ScanOptions With {.Deep = deep})
                job.Run(CancellationToken.None)
                Dim got = job.Files().Where(Function(f) f.State <> State.Lost).Select(AddressOf HashOf).ToHashSet()
                Assert.Empty(Wanted(name).Where(Function(h) Not got.Contains(h)))
            End Using
        Finally
            File.Delete(image)
        End Try
    End Sub

    <Fact> Public Sub NamesFoldersBinAndJournal()
        Dim image = Unpack("ntfs.img")
        Try
            Using job As New ScanJob(New ImageSource(image), New ScanOptions())
                job.Run(CancellationToken.None)
                Dim files = job.Files()
                Assert.Contains(files, Function(f) f.Name = "Παραλία.jpg" AndAlso f.Folder = "Pictures\Summer" AndAlso f.State = State.Excellent)
                Assert.Contains(files, Function(f) f.Name = "Οικογένεια.jpg" AndAlso f.Folder = "Users\Μαρία" AndAlso f.DeletedAt.HasValue)
                Assert.Contains(files, Function(f) f.Name = "Renamed by the bin.jpg" AndAlso f.Folder = "Pictures")
                Assert.DoesNotContain(files, Function(f) f.Name = "kept.txt")
                Assert.Equal(3, job.History.Count)
                Assert.Contains(job.History, Function(d) d.Name = "gone forever.txt" AndAlso d.File Is Nothing)
                Assert.Contains(job.History, Function(d) d.Name = "data.bin" AndAlso d.File IsNot Nothing)
            End Using
        Finally
            File.Delete(image)
        End Try
    End Sub

    ''' <summary>Without any file system the photos are still found, named by the date they were taken.</summary>
    <Fact> Public Sub ContentsOnly()
        Dim image = Unpack("exfat.img")
        Try
            Using f = File.OpenWrite(image)
                f.Write(New Byte(65535) {})
            End Using
            Using job As New ScanJob(New ImageSource(image), New ScanOptions With {.Deep = True})
                job.Run(CancellationToken.None)
                Dim files = job.Files()
                Assert.Contains(files, Function(x) x.Name.Contains("2024-08-12 14.33.10"))
                Assert.Contains(files, Function(x) x.Ext = "docx")
                Assert.Contains(files, Function(x) x.Ext = "pdf")
                Assert.True(files.Where(Function(x) Wanted("exfat.img").Contains(HashOf(x))).Count() >= 5)
            End Using
        Finally
            File.Delete(image)
        End Try
    End Sub

    ''' <summary>A disk full of damage must never stop the search.</summary>
    <Theory> <InlineData("ntfs.img")> <InlineData("fat16.img")> <InlineData("exfat.img")>
    Public Sub DamageIsNoProblem(name As String)
        Dim image = Unpack(name)
        Try
            Dim original = File.ReadAllBytes(image)
            For seed = 1 To 4
                Dim r As New Random(seed), b = DirectCast(original.Clone(), Byte())
                For i = 1 To 20000
                    b(r.Next(b.Length)) = CByte(r.Next(256))
                Next
                File.WriteAllBytes(image, b)
                Using job As New ScanJob(New ImageSource(image), New ScanOptions With {.Deep = True})
                    job.Run(CancellationToken.None)
                    For Each f In job.Files()
                        If f.Size < 10000000 Then HashOf(f)
                    Next
                End Using
            Next
        Finally
            File.Delete(image)
        End Try
    End Sub

    <Fact> Public Sub SafeNames()
        Assert.Equal("a_b_.txt", Saver.Clean("a:b?.txt"))
        Assert.Equal("_CON.txt", Saver.Clean("CON.txt"))
        Assert.Equal("_", Saver.Clean("..."))
        ' a damaged folder name must not lead out of the chosen folder
        Dim f As New FoundFile With {.Name = "x.txt", .Folder = "..\..\Windows"}
        Assert.DoesNotContain("..", Saver.TargetOf(f, "root", True))
    End Sub

    <Fact> Public Sub SavingWritesFilesAndReport()
        Dim image = Unpack("fat16.img"), target = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))
        Try
            Using job As New ScanJob(New ImageSource(image), New ScanOptions())
                job.Run(CancellationToken.None)
                Directory.CreateDirectory(target)
                Dim saved = Saver.Save(job.Files(), target, True, Sub(done, i) Return, CancellationToken.None)
                Assert.All(saved, Sub(s) Assert.Equal("", s.Problem))
                Assert.Empty(Wanted("fat16.img").Except(saved.Select(Function(s) s.Sha256)))
                Assert.Equal(saved.Count + 1, File.ReadAllLines(Saver.WriteReport(saved, target, "test")).Length)
            End Using
        Finally
            File.Delete(image)
            Directory.Delete(target, True)
        End Try
    End Sub
End Class
