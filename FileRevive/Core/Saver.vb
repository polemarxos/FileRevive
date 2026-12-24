Imports System.Collections.Generic
Imports System.IO
Imports System.Linq
Imports System.Security.Cryptography
Imports System.Text
Imports System.Threading

Public Class SavedFile
    Public Property File As FoundFile
    Public Property Path As String = ""
    Public Property Sha256 As String = ""
    Public Property Problem As String = ""
End Class

''' <summary>Copies found files to another disk, with a list of what was done and the SHA-256 of every file.</summary>
Public Module Saver
    ''' <summary>A name Windows accepts.</summary>
    Public Function Clean(name As String) As String
        Dim b As New StringBuilder()
        For Each c In name
            b.Append(If(c < " "c OrElse "<>:""/\|?*".Contains(c), "_"c, c))
        Next
        Dim s = b.ToString().TrimEnd(" "c, "."c)
        If s.Length > 200 Then
            Dim dot = s.LastIndexOf("."c), ext = If(dot > 0 AndAlso s.Length - dot <= 12, s.Substring(dot), "")
            s = s.Substring(0, 200 - ext.Length) & ext
        End If
        Dim stem = s.Split("."c)(0).ToUpperInvariant()
        If {"CON", "PRN", "AUX", "NUL"}.Contains(stem) OrElse (stem.Length = 4 AndAlso (stem.StartsWith("COM") OrElse stem.StartsWith("LPT")) AndAlso Char.IsDigit(stem(3))) Then s = "_" & s
        Return If(s = "", "_", s)
    End Function

    Public Function TargetOf(f As FoundFile, root As String, keepFolders As Boolean) As String
        Dim dir = root
        If keepFolders Then
            If f.Method = Method.Contents Then
                dir = Path.Combine(root, {Tr("Photos"), Tr("Videos"), Tr("Sounds"), Tr("Documents"), Tr("Archives"), Tr("Other files")}(CInt(f.Kind)))
            Else
                For Each part In f.Folder.Split("\"c, StringSplitOptions.RemoveEmptyEntries)
                    dir = Path.Combine(dir, If(part = "?", Tr("Unknown folder"), Clean(part)))
                Next
            End If
        End If
        Return Path.Combine(dir, Clean(f.Name))
    End Function

    Private Function FreeName(wanted As String) As String
        If Not File.Exists(wanted) AndAlso Not Directory.Exists(wanted) Then Return wanted
        Dim stem = Path.Combine(Path.GetDirectoryName(wanted), Path.GetFileNameWithoutExtension(wanted)), ext = Path.GetExtension(wanted), i = 2
        While File.Exists(stem & " (" & i & ")" & ext)
            i += 1
        End While
        Return stem & " (" & i & ")" & ext
    End Function

    Public Function Save(files As IReadOnlyList(Of FoundFile), root As String, keepFolders As Boolean, report As Action(Of Long, Integer), cancel As CancellationToken) As List(Of SavedFile)
        Dim out As New List(Of SavedFile), done = 0L, buffer(1048575) As Byte, index = 0
        For Each f In files
            If cancel.IsCancellationRequested Then Exit For
            Dim s As New SavedFile With {.File = f}, target = "", before = done
            Try
                target = FreeName(TargetOf(f, root, keepFolders))
                Directory.CreateDirectory(Path.GetDirectoryName(target))
                Using hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256)
                    Using src = f.Open(), dst As New FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1)
                        Do
                            cancel.ThrowIfCancellationRequested()
                            Dim n = src.Read(buffer, 0, buffer.Length)
                            If n <= 0 Then Exit Do
                            hash.AppendData(buffer, 0, n)
                            dst.Write(buffer, 0, n)
                            done += n
                            report(done, index)
                        Loop
                    End Using
                    s.Sha256 = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant()
                End Using
                s.Path = target
                Try
                    If f.Created.HasValue Then File.SetCreationTimeUtc(target, f.Created.Value.ToUniversalTime())
                    If f.Modified.HasValue Then File.SetLastWriteTimeUtc(target, f.Modified.Value.ToUniversalTime())
                Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is ArgumentException OrElse TypeOf ex Is UnauthorizedAccessException
                End Try
            Catch ex As OperationCanceledException
                Remove(target)
                Exit For
            Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException OrElse TypeOf ex Is ArgumentException OrElse TypeOf ex Is NotSupportedException
                Remove(target)
                s.Problem = ex.Message
                Log.Write("Could not save a file", ex)
                done = before + f.Size
                ' a full disk will not take the next one either
                If (ex.HResult And &HFFFF) = 112 Then
                    out.Add(s)
                    Exit For
                End If
            End Try
            out.Add(s)
            index += 1
            report(done, index)
        Next
        Return out
    End Function

    Private Sub Remove(path_ As String)
        Try
            If path_ <> "" Then File.Delete(path_)
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
        End Try
    End Sub

    ''' <summary>The list next to the saved files, for Excel: UTF-8 with a mark, separated by semicolons.</summary>
    Public Function WriteReport(saved As List(Of SavedFile), root As String, source As String) As String
        Dim target = FreeName(Path.Combine(root, "FileRevive " & Date.Now.ToString("yyyy-MM-dd HH.mm") & ".csv"))
        Dim q = Function(s As String) """" & If(s.Length > 0 AndAlso "=+-@".Contains(s(0)), "'", "") & s.Replace("""", """""") & """"
        Using w As New StreamWriter(target, False, New UTF8Encoding(True))
            w.WriteLine(String.Join(";", {Tr("Name"), Tr("Original folder"), Tr("Size"), Tr("Found by"), Tr("Condition"), Tr("Changed"), Tr("Deleted"), Tr("Saved as"), "SHA-256", Tr("Source"), Tr("Position on the disk"), Tr("Problem")}.Select(q)))
            For Each s In saved
                Dim f = s.File, first = If(f.Extents.Length > 0, f.Extents(0).Offset.ToString(), "")
                w.WriteLine(String.Join(";", {q(f.Name), q(f.Folder), f.Size.ToString(), q(Words.OfMethod(f.Method)), q(Words.OfState(f)), Time(f.Modified), Time(f.DeletedAt), q(s.Path), s.Sha256, q(source), first, q(s.Problem)}))
            Next
        End Using
        Return target
    End Function
    Private Function Time(d As Date?) As String
        Return If(d.HasValue, d.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"), "")
    End Function

    ''' <summary>Copies a whole disk into one file. Places that cannot be read become zeros. Returns the SHA-256.</summary>
    Public Function CopyDisk(source As BlockSource, target As String, report As Action(Of Long), cancel As CancellationToken) As String
        Dim buffer(4194303) As Byte, at = 0L
        Try
            Using hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256), dst As New FileStream(target, FileMode.Create, FileAccess.Write, FileShare.Read, 1)
                While at < source.Length
                    cancel.ThrowIfCancellationRequested()
                    Dim want = CInt(Math.Min(buffer.Length, source.Length - at)), n = source.ReadAt(at, buffer, 0, want)
                    If n < want Then Array.Clear(buffer, Math.Max(0, n), want - Math.Max(0, n))
                    dst.Write(buffer, 0, want)
                    hash.AppendData(buffer, 0, want)
                    at += want
                    report(at)
                End While
                dst.Flush(True)
                Return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant()
            End Using
        Catch
            Remove(target)
            Throw
        End Try
    End Function
End Module

Public Module Words
    Public Function OfMethod(m As Method) As String
        Return {Tr("Windows snapshot"), Tr("List of files"), Tr("Old list of files"), Tr("Contents")}(CInt(m))
    End Function
    Public Function OfState(f As FoundFile) As String
        If f.State = State.Lost Then Return If(f.Erased, Tr("Erased by the disk"), Tr("Overwritten"))
        If f.State = State.Partial_ Then Return If(f.Reused > 0, Tr("{0}% overwritten", Math.Clamp(CInt(f.Reused * 100), 1, 99)), Tr("Incomplete"))
        Return If(f.State = State.Excellent, Tr("Excellent"), Tr("Good"))
    End Function
    Public Function OfKind(k As Kind) As String
        Return {Tr("Photos"), Tr("Videos"), Tr("Sounds"), Tr("Documents"), Tr("Archives"), Tr("Other files")}(CInt(k))
    End Function
End Module
