Imports System.Collections.Generic
Imports System.Diagnostics
Imports System.Drawing
Imports System.IO
Imports System.Linq
Imports System.Security.Cryptography
Imports System.Threading.Tasks
Imports System.Windows.Forms

''' <summary>
''' LostTrace.exe --selftest folder image [known-files-folder]: uses the real windows on a disk copy, looks for cut-off texts, and
''' saves pictures of every screen. LostTrace.exe --selftest folder drive X: known-files-folder searches a real drive.
''' </summary>
Public Module SelfTest

    Private ReadOnly _lines As New List(Of String)
    Private _bad As Integer
    Private _out As String

    Private Sub Check(name As String, ok As Boolean, Optional detail As String = "")
        _lines.Add(If(ok, "ok    ", "FAIL  ") & name & If(detail = "", "", "  " & detail))
        ' also at once, so that a test that hangs shows how far it came
        File.WriteAllLines(Path.Combine(_out, "selftest.txt"), _lines)
        If Not ok Then _bad += 1
    End Sub

    Private Sub Wait(job As Task)
        Dim w = Stopwatch.StartNew()
        While Not job.IsCompleted AndAlso w.Elapsed.TotalMinutes < 6
            Application.DoEvents()
            Threading.Thread.Sleep(5)
        End While
        job.GetAwaiter().GetResult()
        Application.DoEvents()
    End Sub
    Private Sub Pause(ms As Integer)
        Dim w = Stopwatch.StartNew()
        While w.ElapsedMilliseconds < ms
            Application.DoEvents()
            Threading.Thread.Sleep(5)
        End While
    End Sub

    Public Function Run(folder As String, options As String()) As Integer
        _out = Path.GetFullPath(folder)
        Directory.CreateDirectory(_out)
        AppSettings.DataFolder = Path.Combine(_out, "data")
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException)
        ' DoEvents without a main loop takes the window thread's context away: work after Await would go on in another thread
        WindowsFormsSynchronizationContext.AutoInstall = False
        Threading.SynchronizationContext.SetSynchronizationContext(New WindowsFormsSynchronizationContext())
        Try
            If options(0) = "drive" Then
                RealDrive(options(1), options(2))
            Else
                For Each language_ In {"el", "en"}
                    For Each look In {1, 2}
                        Screens(Path.GetFullPath(options(0)), language_, look, If(options.Length > 1, options(1), ""))
                    Next
                Next
            End If
        Catch ex As Exception
            Check("finished without an exception", False, ex.ToString())
        End Try
        File.WriteAllLines(Path.Combine(_out, "selftest.txt"), _lines.Append(If(_bad = 0, "ALL OK", _bad & " PROBLEMS")))
        Return If(_bad = 0, 0, 1)
    End Function

    Private Function Hashes(folder As String) As Dictionary(Of String, String)
        Dim out As New Dictionary(Of String, String)
        For Each f In Directory.GetFiles(folder, "*", SearchOption.AllDirectories)
            Using s = File.OpenRead(f)
                out(Convert.ToHexString(SHA256.HashData(s))) = Path.GetFileName(f)
            End Using
        Next
        Return out
    End Function

    ''' <summary>Real Windows calls: opens the drive, searches it and compares with the originals.</summary>
    Private Sub RealDrive(letter As String, known As String)
        For Each p In Devices.Drives().Concat(Devices.Disks())
            _lines.Add("      " & p.Path & " | " & p.Title & " | " & p.Detail & " | disk " & p.DiskNumber & " | usb " & p.IsUsb & " | trim " & p.Trims)
        Next
        Dim place_ = Devices.Drives().First(Function(p) p.Letter.Equals(letter, StringComparison.OrdinalIgnoreCase)), want = Hashes(known)
        For Each deep In {False, True}
            Using job As New ScanJob(place_.Open(), New ScanOptions With {.Deep = deep, .Snapshots = Function() Devices.Snapshots(letter)})
                job.Run(Nothing)
                Dim got As New HashSet(Of String)
                For Each f In job.Files()
                    Using s = f.Open()
                        Dim h = Convert.ToHexString(SHA256.HashData(s))
                        If want.ContainsKey(h) Then got.Add(h)
                        _lines.Add("      " & f.Method.ToString() & " " & f.State.ToString() & " " & f.Folder & "\" & f.Name & " " & f.Size & " " & f.DeletedAt.ToString() & If(want.ContainsKey(h), " = original", ""))
                    End Using
                Next
                For Each d In job.History.Take(40)
                    _lines.Add("      journal " & d.Time.ToString("u") & " " & d.Folder & "\" & d.Name)
                Next
                Check(If(deep, "deep", "quick") & " search of " & letter, got.Count = want.Count, got.Count & " of " & want.Count & " files exactly as they were")
            End Using
        Next
    End Sub

    Private Sub Picture(f As Form, name As String)
        f.Refresh()
        Application.DoEvents()
        Audit(f, name)
        ' where a window cannot draw itself into a picture (Wine), a script outside takes it from the screen
        If Environment.GetEnvironmentVariable("LOSTTRACE_TEST_SCREEN") <> "" Then
            Dim mark = Path.Combine(_out, "now.txt"), w = Stopwatch.StartNew()
            f.Location = Point.Empty
            f.Activate()
            Pause(400)
            File.WriteAllText(mark, name & " " & f.Width & "x" & f.Height)
            While File.Exists(mark) AndAlso w.Elapsed.TotalSeconds < 15
                Pause(50)
            End While
            Return
        End If
        Using b As New Bitmap(f.ClientSize.Width, f.ClientSize.Height), whole As New Bitmap(f.Width, f.Height)
            f.DrawToBitmap(whole, New Rectangle(0, 0, f.Width, f.Height))
            Dim at = f.PointToScreen(Point.Empty)
            Using g = Graphics.FromImage(b)
                g.DrawImage(whole, f.Left - at.X, f.Top - at.Y)
            End Using
            b.Save(Path.Combine(_out, name & ".png"))
        End Using
    End Sub

    ''' <summary>Looks for texts that do not fit, controls outside their parent and controls on top of each other.</summary>
    Private Sub Audit(root As Control, name As String)
        For Each c As Control In root.Controls
            If Not c.Visible Then Continue For
            Dim where = name & " / " & c.GetType().Name & " """ & If(c.Text.Length > 40, c.Text.Substring(0, 40), c.Text) & """"
            If TypeOf c Is FlatButton AndAlso c.Text <> "" AndAlso Not TypeOf c Is Picker AndAlso Not TypeOf c Is NavButton Then
                Dim need = TextRenderer.MeasureText(c.Text, c.Font, Size.Empty, TextFormatFlags.NoPadding).Width + If(DirectCast(c, FlatButton).GlyphName = "", Px(12), Px(34))
                If need > c.Width Then Check(where, False, $"text needs {need}, has {c.Width}")
                need = DirectCast(c, FlatButton).TextLeft + TextRenderer.MeasureText(c.Text, c.Font, Size.Empty, TextFormatFlags.NoPadding).Width
                If need > c.Width Then Check(where, False, $"text is drawn up to {need}, the button ends at {c.Width}")
            ElseIf TypeOf c Is NavButton OrElse TypeOf c Is Picker Then
                Dim need = TextRenderer.MeasureText(c.Text, c.Font, Size.Empty, TextFormatFlags.NoPadding).Width + If(TypeOf c Is Picker, Px(38), Px(52))
                If need > c.Width Then Check(where, False, $"text needs {need}, has {c.Width}")
            ElseIf TypeOf c Is TextLine AndAlso Not DirectCast(c, TextLine).OneLine AndAlso Not c.GetType().Name = "SideLabel" Then
                Dim need = DirectCast(c, TextLine).HeightFor(c.Width)
                If need > c.Height + 1 Then Check(where, False, $"height needs {need}, has {c.Height}")
            End If
            If Not TypeOf root Is Page AndAlso (c.Right > root.ClientSize.Width + 1 OrElse c.Bottom > root.ClientSize.Height + 1 OrElse c.Left < 0 OrElse c.Top < 0) Then
                Check(where, False, $"outside its parent {c.Bounds} in {root.ClientSize}")
            End If
            For Each d As Control In root.Controls
                If d IsNot c AndAlso d.Visible AndAlso root.Controls.GetChildIndex(d) > root.Controls.GetChildIndex(c) AndAlso
                   Rectangle.Intersect(c.Bounds, d.Bounds).Width > 1 AndAlso Rectangle.Intersect(c.Bounds, d.Bounds).Height > 1 AndAlso Not TypeOf root Is Field AndAlso Not TypeOf root Is ResultsView Then
                    Check(where, False, "overlaps " & d.GetType().Name & " """ & d.Text & """")
                End If
            Next
            If TypeOf c Is Page AndAlso DirectCast(c, Page).HorizontalScroll.Visible Then Check(where, False, "has a sideways scroll bar")
            ' the preview shows only the start of a text, on purpose
            If Not TypeOf c Is ListView AndAlso Not TypeOf c Is PreviewPane Then Audit(c, name)
        Next
    End Sub

    Private Sub Screens(image_ As String, language_ As String, look As Integer, known As String)
        Dim tag = language_ & If(look = 1, "-light-", "-dark-")
        Lang.Init(language_)
        Theme.Init(look)
        AppSettings.Current.Language = language_
        AppSettings.Current.Theme = look
        Devices.Samples = New List(Of Place) From {
            New Place With {.Path = "c", .Letter = "C:", .Title = "C:  Windows", .Detail = "NTFS · 931 GB · Samsung SSD 990 PRO · SSD", .Trims = True, .DiskNumber = 0},
            New Place With {.Path = "d", .Letter = "D:", .Title = "D:  " & If(language_ = "el", "Αρχεία", "Files"), .Detail = "NTFS · 3.6 TB · WDC WD40EZAX · HDD", .DiskNumber = 1},
            New Place With {.Path = "e", .Letter = "E:", .Title = "E:  USB", .Detail = "FAT32 · 58.2 GB · Kingston DataTraveler", .IsUsb = True, .DiskNumber = 2},
            New Place With {.Path = "p", .Title = Tr("Disk {0}", 1), .Detail = "3.6 TB · WDC WD40EZAX · HDD", .IsWhole = True, .DiskNumber = 1}}
        Dim asked As New List(Of String)
        AskDialog.AutoAnswer = Function(q)
                                   asked.Add(q)
                                   Return False
                               End Function
        Dim f As New MainForm()
        f.Show()
        Pause(200)
        Dim page_ = DirectCast(f.PageAt(0), RecoverPage)
        Picture(f, tag & "1-start")
        For Each r In All(Of PlaceRow)(f).Where(Function(x) x.Place.Path = "c").Take(1)
            r.Parent.GetType().GetMethod("Choose").Invoke(r.Parent, {r.Place})
        Next
        page_.ChooseDeep()
        Picture(f, tag & "2-deep")
        page_.UseImage(image_)
        Dim job = page_.Start(New Place With {.Image = image_, .Title = Path.GetFileName(image_)})
        Wait(job)
        Pause(200)
        Dim list = All(Of DataList)(page_).First()
        Check(tag & "files found", list.VirtualListSize > 5, list.VirtualListSize.ToString())
        Dim shown = page_.Results.ShownForTest()
        Dim photo = shown.FirstOrDefault(Function(x) x.Ext = "jpg" AndAlso x.State = State.Excellent)
        For Each x In shown.Take(3)
            x.Ticked = True
        Next
        If photo IsNot Nothing Then page_.Reveal(photo)
        page_.Results.RefreshForTest()
        Pause(600)
        Check(tag & "preview of a photo", Not All(Of PreviewPane)(f).First().StateForTest().StartsWith("no picture"), All(Of PreviewPane)(f).First().StateForTest())
        Picture(f, tag & "3-results")
        Dim other = shown.FirstOrDefault(Function(x) x.Kind = Kind.Archive)
        If other IsNot Nothing Then page_.Reveal(other)
        Pause(300)
        Check(tag & "preview of bytes", All(Of PreviewPane)(f).First().StateForTest().Contains("text True"), All(Of PreviewPane)(f).First().StateForTest())
        Picture(f, tag & "4-bytes")
        If look = 1 Then
            Dim target = Path.Combine(_out, "saved-" & language_)
            If Directory.Exists(target) Then Directory.Delete(target, True)
            Wait(page_.Results.SaveTo(shown, target, True))
            Check(tag & "saved", asked.Any(Function(q) q.StartsWith(Tr("The files are saved"))), String.Join(" | ", asked))
            If known <> "" Then
                Dim got = Hashes(target), want = Hashes(known)
                Check(tag & "saved files are the originals", want.Keys.All(Function(h) got.ContainsKey(h)), String.Join(" ", want.Where(Function(h) Not got.ContainsKey(h.Key)).Select(Function(h) h.Value)))
            End If
        End If
        f.Go(1)
        Pause(100)
        Picture(f, tag & "5-history")
        f.Go(2)
        Pause(200)
        Picture(f, tag & "6-copy")
        If look = 1 Then
            Dim copy_ = Path.Combine(_out, "copy-" & language_ & ".img")
            Wait(DirectCast(f.PageAt(2), CopyPage).Copy(New Place With {.Image = image_, .Title = "D:"}, copy_))
            Check(tag & "disk copy", SHA256.HashData(File.ReadAllBytes(copy_)).SequenceEqual(SHA256.HashData(File.ReadAllBytes(image_))))
            Pause(100)
            Picture(f, tag & "7-copied")
            File.Delete(copy_)
        End If
        f.Go(3)
        Picture(f, tag & "8-methods")
        f.Go(4)
        Picture(f, tag & "9-settings")
        Using d As New SaveDialog(12, 34567890, New Place With {.Letter = Path.GetPathRoot(_out).Substring(0, 2)})
            d.TryForTest(Path.Combine(_out, "x"))
            d.Show(f)
            DirectCast(All(Of FlatButton)(d).First(Function(b) b.Text = Tr("Recover")), FlatButton).PerformClick()
            Application.DoEvents()
            Check(tag & "refuses the same drive", d.Visible AndAlso All(Of Tick)(d).Count(Function(t) t.Visible) = 2)
            Picture(d, tag & "10-save")
        End Using
        ' the smallest window
        f.Go(0)
        f.Size = f.MinimumSize
        Pause(100)
        Picture(f, tag & "11-small")
        f.Close()
        f.Dispose()
    End Sub

    Private Iterator Function All(Of T As Control)(root As Control) As IEnumerable(Of T)
        For Each c As Control In root.Controls
            If TypeOf c Is T Then Yield DirectCast(c, T)
            For Each inner In All(Of T)(c)
                Yield inner
            Next
        Next
    End Function
End Module
