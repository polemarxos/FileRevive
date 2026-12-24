Imports System.Collections.Generic
Imports System.Drawing
Imports System.IO
Imports System.Linq
Imports System.Threading
Imports System.Threading.Tasks
Imports System.Windows.Forms

''' <summary>What was found: list, filters, preview and saving.</summary>
Public Class ResultsView
    Inherits Panel

    Private ReadOnly _back As New FlatButton("", Look.Normal, "back") With {.AccessibleName = Tr("New search")}
    Private ReadOnly _title As New TextLine("", Theme.Section) With {.OneLine = True}
    Private ReadOnly _search As New Field(Tr("Search in names and folders"))
    Private ReadOnly _kind As Picker
    Private ReadOnly _filter As New FlatButton(Tr("Show"), Look.Normal, "eye")
    Private ReadOnly _list As DataList
    Private ReadOnly _preview As New PreviewPane()
    Private ReadOnly _status As New TextLine("", Theme.Body, True)
    Private ReadOnly _all As New FlatButton(Tr("Choose all shown"))
    Private ReadOnly _save As New FlatButton(Tr("Recover..."), Look.Primary, "out")
    Private ReadOnly _cancel As New FlatButton(Tr("Cancel"))
    Private ReadOnly _bar As New Progress_()
    Private ReadOnly _top, _foot As Row
    Private ReadOnly _typing As New System.Windows.Forms.Timer With {.Interval = 250}
    Private _files As New List(Of FoundFile)
    Private _shown As New List(Of FoundFile)
    Private _place As Place
    Private _job As ScanJob
    Private _source As CancellationTokenSource

    Public Event BackClicked()

    Public Sub New()
        DoubleBuffered = True
        BackColor = Theme.Back
        _kind = New Picker(Function() KindChoices(), "", 170) With {.AccessibleName = Tr("Kind of file")}
        _search.Width = Px(230)
        _search.Box.PlaceholderText = Tr("Search in names and folders")
        _list = New DataList(Tr("Files found"), New ListColumn(Tr("Name"), 170, fill_:=0.5), New ListColumn(Tr("Original folder"), 130, fill_:=0.5), New ListColumn(Tr("Size"), 78, True), New ListColumn(Tr("Deleted"), 142), New ListColumn(Tr("Condition"), 136)) With {
            .Cells = AddressOf Cells, .TickOf = Function(i) _shown(i).Ticked, .GlyphOf = Function(i) GlyphFor(_shown(i).Kind), .ColorOf = AddressOf ColorFor, .SortColumn = 4}
        _top = New Row(_title, _back, _title, _search, _kind, _filter)
        _foot = New Row(_status, _status, _all, _save)
        Controls.AddRange({_top, _list, _preview, _bar, _foot})
        AddHandler _back.Click, Sub() RaiseEvent BackClicked()
        AddHandler _kind.Changed, Sub() Refill()
        AddHandler _typing.Tick, Sub()
                                     _typing.Stop()
                                     Refill()
                                 End Sub
        AddHandler _search.Box.TextChanged, Sub()
                                                _typing.Stop()
                                                _typing.Start()
                                            End Sub
        AddHandler _filter.Click, Sub() ShowFilterMenu()
        AddHandler _list.SortChanged, Sub() Refill()
        AddHandler _list.Ticked, Sub(rows)
                                     Dim on_ = Not rows.All(Function(i) _shown(i).Ticked)
                                     For Each i In rows
                                         _shown(i).Ticked = on_
                                     Next
                                     ShowStatus()
                                 End Sub
        AddHandler _list.SelectedIndexChanged, Sub() ShowSelected()
        AddHandler _list.VirtualItemsSelectionRangeChanged, Sub() ShowSelected()
        AddHandler _all.Click, Sub()
                                   Dim on_ = Not (_shown.Count > 0 AndAlso _shown.All(Function(f) f.Ticked))
                                   For Each f In _shown
                                       f.Ticked = on_
                                   Next
                                   _list.Invalidate()
                                   ShowStatus()
                               End Sub
        AddHandler _save.Click, Sub() AskAndSave()
        AddHandler _cancel.Click, Sub()
                                      _cancel.Enabled = False
                                      _source?.Cancel()
                                  End Sub
        _bar.Visible = False
        ' both texts of the button fit
        Dim other = TextRenderer.MeasureText(Tr("Choose none"), _all.Font).Width + Px(34)
        _all.Width = Math.Max(_all.Width, other)
        ShowStatus()
    End Sub

    Public ReadOnly Property IsSaving As Boolean
        Get
            Return _source IsNot Nothing
        End Get
    End Property

    Public Sub Clear()
        _preview.Display(Nothing)
        _files = New List(Of FoundFile)
        _shown = New List(Of FoundFile)
        _list.SetCount(0)
    End Sub

    Public Sub Fill(job As ScanJob, place_ As Place)
        _job = job
        _place = place_
        _files = job.Files()
        _kind.Value = ""
        _kind.Text = KindChoices()(0).Value
        _search.Value = ""
        _typing.Stop()
        Refill()
        If job.Notes.Count > 0 Then BeginInvoke(Sub() AskDialog.Tell(FindForm(), Tr("About this search"), String.Join(vbLf & vbLf, job.Notes)))
    End Sub

    Public Sub Reveal(f As FoundFile)
        If Not _shown.Contains(f) Then
            _shown.Insert(0, f)
            _list.SetCount(_shown.Count)
        End If
        Dim i = _shown.IndexOf(f)
        _list.SelectedIndices.Clear()
        _list.SelectedIndices.Add(i)
        _list.EnsureVisible(i)
        _list.Focus()
    End Sub

    Friend Function ShownForTest() As List(Of FoundFile)
        Return _shown.ToList()
    End Function
    Friend Sub RefreshForTest()
        _list.Invalidate()
        ShowStatus()
    End Sub

    Private Function KindChoices() As List(Of KeyValuePair(Of String, String))
        Dim out As New List(Of KeyValuePair(Of String, String)) From {KeyValuePair.Create("", Tr("All kinds"))}
        For Each k In [Enum].GetValues(Of Kind)()
            Dim n = _files.Where(Function(f) f.Kind = k AndAlso IsAllowed(f)).Count()
            out.Add(KeyValuePair.Create(CInt(k).ToString(), Words.OfKind(k) & " (" & Fmt.Number(n) & ")"))
        Next
        Return out
    End Function

    Private Shared Function IsAllowed(f As FoundFile) As Boolean
        Return Not (AppSettings.Current.HideLost AndAlso f.State = State.Lost) AndAlso Not (AppSettings.Current.HideSystem AndAlso f.IsSystem)
    End Function

    Private Sub ShowFilterMenu()
        Dim m = Menus.Make(), s = AppSettings.Current
        Menus.Add(m, Tr("Overwritten and erased files"), Sub()
                                                             s.HideLost = Not s.HideLost
                                                             s.Save()
                                                             Refill()
                                                         End Sub).Checked = Not s.HideLost
        Menus.Add(m, Tr("Files of Windows and programs"), Sub()
                                                              s.HideSystem = Not s.HideSystem
                                                              s.Save()
                                                              Refill()
                                                          End Sub).Checked = Not s.HideSystem
        m.Show(_filter, New Point(0, _filter.Height))
    End Sub

    Private Sub Refill()
        Dim words_ = _search.Value.Split(" "c, StringSplitOptions.RemoveEmptyEntries), kind_ = If(_kind.Value = "", -1, Integer.Parse(_kind.Value))
        Dim list = _files.Where(Function(f) IsAllowed(f) AndAlso (kind_ < 0 OrElse CInt(f.Kind) = kind_) AndAlso
                                    words_.All(Function(w) f.Name.Contains(w, StringComparison.CurrentCultureIgnoreCase) OrElse f.Folder.Contains(w, StringComparison.CurrentCultureIgnoreCase)))
        Dim down = _list.Descending, byName = StringComparer.CurrentCultureIgnoreCase
        Select Case _list.SortColumn
            Case 0 : list = If(down, list.OrderByDescending(Function(f) f.Name, byName), list.OrderBy(Function(f) f.Name, byName))
            Case 1 : list = If(down, list.OrderByDescending(Function(f) f.Folder, byName), list.OrderBy(Function(f) f.Folder, byName)).ThenBy(Function(f) f.Name, byName)
            Case 2 : list = If(down, list.OrderByDescending(Function(f) f.Size), list.OrderBy(Function(f) f.Size))
            Case 3 : list = If(down, list.OrderBy(Function(f) If(f.DeletedAt, Date.MinValue)), list.OrderByDescending(Function(f) If(f.DeletedAt, Date.MinValue)))
            Case Else : list = If(down, list.OrderByDescending(Function(f) f.State).ThenByDescending(Function(f) f.Reused), list.OrderBy(Function(f) f.State).ThenBy(Function(f) f.Reused)).ThenBy(Function(f) f.Method).ThenBy(Function(f) f.Folder, byName).ThenBy(Function(f) f.Name, byName)
        End Select
        _shown = list.ToList()
        _list.SetCount(_shown.Count)
        If _shown.Count > 0 Then _list.EnsureVisible(0)
        _preview.Display(Nothing)
        ShowStatus()
    End Sub

    Private Function Cells(i As Integer) As String()
        Dim f = _shown(i)
        Return {f.Name, FolderText(f), Fmt.Bytes(f.Size), If(f.DeletedAt.HasValue, f.DeletedAt.Value.ToLocalTime().ToString("g"), ""), Words.OfState(f)}
    End Function

    Friend Shared Function FolderText(f As FoundFile) As String
        If f.Method = Method.Contents Then Return Tr("(found by contents)")
        Return If(f.Folder = "", "\", If(f.Folder = "?", Tr("Unknown folder"), If(f.Folder.StartsWith("?\"), Tr("Unknown folder") & f.Folder.Substring(1), f.Folder)))
    End Function

    Private Function ColorFor(row As Integer, column As Integer) As Color
        If column <> 4 Then Return Color.Empty
        Select Case _shown(row).State
            Case State.Lost : Return Theme.Danger
            Case State.Partial_ : Return Theme.Warn
            Case Else : Return Theme.Good
        End Select
    End Function

    Friend Shared Function GlyphFor(k As Kind) As String
        Return {"picture", "film", "note", "file", "box", "file"}(CInt(k))
    End Function

    Private Sub ShowSelected()
        Dim rows = _list.SelectedIndices
        _preview.Display(If(rows.Count = 1 AndAlso rows(0) < _shown.Count, _shown(rows(0)), Nothing))
    End Sub

    Private Sub ShowStatus()
        Dim chosen = _files.Where(Function(f) f.Ticked).ToList(), hidden = _files.Count - _shown.Count
        Dim name_ = If(_place Is Nothing, "", If(_place.Letter <> "", _place.Letter, _place.Title))
        _title.Say(If(_files.Count = 0, Tr("Nothing was found"), Tr("{0} files", Fmt.Number(_files.Count))) & If(name_ = "", "", " · " & name_))
        If _source Is Nothing Then
            _status.Say(If(chosen.Count > 0, Tr("{0} chosen, {1}", Fmt.Number(chosen.Count), Fmt.Bytes(chosen.Sum(Function(f) f.Size))),
                           If(_files.Count = 0, Tr("Try the deep search."), Tr("Tick the files you want back.")) & If(hidden > 0, " " & Tr("{0} are hidden.", Fmt.Number(hidden)), "")), Color.Empty)
        End If
        _all.Text = If(_shown.Count > 0 AndAlso _shown.All(Function(f) f.Ticked), Tr("Choose none"), Tr("Choose all shown"))
        _all.Enabled = _source Is Nothing AndAlso _shown.Count > 0
        _save.Enabled = _source Is Nothing AndAlso chosen.Count > 0
        _back.Enabled = _source Is Nothing
        _all.Invalidate()
        _top.PerformLayout()
    End Sub

    Private Async Sub AskAndSave()
        Dim chosen = _files.Where(Function(f) f.Ticked).ToList(), size = chosen.Sum(Function(f) f.Size), target = "", keep = True
        Using d As New SaveDialog(chosen.Count, size, _place)
            If d.ShowDialog(FindForm()) <> DialogResult.OK Then Return
            target = d.Folder
            keep = AppSettings.Current.KeepFolders
        End Using
        Await SaveTo(chosen, target, keep)
    End Sub

    Friend Async Function SaveTo(chosen As List(Of FoundFile), target As String, keep As Boolean) As Task
        Dim size = chosen.Sum(Function(f) f.Size), next_ = 0L
        _source = New CancellationTokenSource()
        _cancel.Enabled = True
        _foot.Controls.Add(_cancel)
        _bar.Value = 0
        _bar.Visible = True
        ShowStatus()
        _foot.PerformLayout()
        Dim progress As New Progress(Of (Done As Long, Index As Integer))(Sub(p)
                                                                              If Environment.TickCount64 < next_ OrElse _source Is Nothing Then Return
                                                                              next_ = Environment.TickCount64 + 80
                                                                              _bar.Value = If(size = 0, 0, p.Done / size)
                                                                              _status.Say(Tr("Saving {0} of {1}...", Math.Min(p.Index + 1, chosen.Count), chosen.Count))
                                                                          End Sub)
        Dim saved As List(Of SavedFile) = Nothing, report_ = "", problem = "", token = _source.Token, name_ = _place.Title
        Try
            Await Task.Run(Sub()
                               Directory.CreateDirectory(target)
                               saved = Saver.Save(chosen, target, keep, Sub(done, index) DirectCast(progress, IProgress(Of (Long, Integer))).Report((done, index)), token)
                               If saved.Count > 0 Then report_ = Saver.WriteReport(saved, target, name_)
                           End Sub)
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            Log.Write("Saving stopped", ex)
            problem = ex.Message
        End Try
        Dim cancelled = _source.IsCancellationRequested
        _source.Dispose()
        _source = Nothing
        If IsDisposed Then Return
        _foot.Controls.Remove(_cancel)
        _bar.Visible = False
        If saved IsNot Nothing Then
            For Each s In saved.Where(Function(x) x.Problem = "")
                s.File.Ticked = False
            Next
        End If
        _list.Invalidate()
        ShowStatus()
        _foot.PerformLayout()
        Dim good = If(saved Is Nothing, 0, saved.Where(Function(s) s.Problem = "").Count()), bad = If(saved Is Nothing, 0, saved.Count - good)
        Log.Write("Saved " & good & " files, " & bad & " problems")
        Dim text_ = Tr("{0} files are in {1}.", Fmt.Number(good), target)
        If bad > 0 Then text_ &= " " & Tr("{0} could not be saved: {1}", bad, saved.First(Function(s) s.Problem <> "").Problem)
        If problem <> "" Then text_ &= vbLf & problem
        If report_ <> "" Then text_ &= vbLf & vbLf & Tr("The list with the SHA-256 of every file is next to them: {0}", Path.GetFileName(report_))
        If AskDialog.Ask(FindForm(), If(cancelled, Tr("Saving was cancelled"), If(bad > 0 OrElse problem <> "", Tr("Saved, with problems"), Tr("The files are saved"))), text_, Tr("Open the folder"), Tr("Close")) Then Shell.OpenFolder(target)
    End Function

    Protected Overrides Sub OnLayout(e As LayoutEventArgs)
        If _foot Is Nothing Then Return
        Dim pad = Px(20), w = ClientSize.Width - pad * 2, h = Px(38), side = Math.Min(Px(250), w \ 4), y = pad
        ' the search field gives way first in a narrow window
        _search.Width = Math.Clamp(w - Px(620), Px(140), Px(300))
        _top.SetBounds(pad, y, w, h) : y += h + Px(14)
        Dim bottom_ = ClientSize.Height - Px(14) - h
        Dim footHeight = Math.Max(h, _foot.HeightFor(w))
        bottom_ = ClientSize.Height - Px(14) - footHeight
        _foot.SetBounds(pad, bottom_, w, footHeight)
        _bar.SetBounds(pad, bottom_ - Px(12), w, Px(6))
        Dim listHeight = Math.Max(Px(60), bottom_ - y - Px(18))
        ' in a narrow window the list needs all the space
        Dim room = w >= Px(960)
        _preview.Visible = room
        _list.SetBounds(pad, y, If(room, w - side - Px(14), w), listHeight)
        _preview.SetBounds(pad + w - side, y, side, listHeight)
    End Sub
End Class

''' <summary>A look at one file: the picture, the first lines of a text, or the first bytes.</summary>
Public Class PreviewPane
    Inherits Panel
    Private ReadOnly _picture As New PictureBox With {.SizeMode = PictureBoxSizeMode.Zoom}
    Private ReadOnly _text As New TextLine("", New Font("Consolas", 9.0F * Theme.Extra))
    Private ReadOnly _name As New TextLine("", Theme.Bold), _facts As New TextLine("", Theme.Small, True)
    Private _file As FoundFile
    Private _turn As Integer

    Public Sub New()
        DoubleBuffered = True
        SetStyle(ControlStyles.ResizeRedraw, True)
        BackColor = Theme.Back
        _picture.BackColor = Theme.Surface
        _text.BackColor = Theme.Surface
        _name.BackColor = Theme.Surface
        _facts.BackColor = Theme.Surface
        Controls.AddRange({_picture, _text, _name, _facts})
        Display(Nothing)
    End Sub

    ''' <summary>For the self-test: what is really there.</summary>
    Friend Function StateForTest() As String
        Dim b = TryCast(_picture.Image, Bitmap)
        Return If(b Is Nothing, "no picture", b.Width & "x" & b.Height & " " & b.GetPixel(b.Width \ 2, b.Height \ 2).ToString()) & " " & _picture.Bounds.ToString() & " text " & _text.Visible & " " & _text.Text.Length & " " & _text.Bounds.ToString()
    End Function

    Protected Overrides Sub OnPaintBackground(e As PaintEventArgs)
        MyBase.OnPaintBackground(e)
        FillRound(e.Graphics, New RectangleF(0.5F, 0.5F, Width - 1.5F, Height - 1.5F), Px(10), Theme.Surface, Theme.Line)
    End Sub

    Public Async Sub Display(f As FoundFile)
        _file = f
        _turn += 1
        Dim turn = _turn, old = _picture.Image
        _picture.Image = Nothing
        old?.Dispose()
        _picture.Visible = False
        _text.Visible = False
        If f Is Nothing Then
            _name.Say(Tr("Preview"))
            _facts.Say(Tr("Click a file to see it before you save it."))
            Place()
            Return
        End If
        _name.Say(f.Name)
        Dim lines As New List(Of String) From {Fmt.Bytes(f.Size) & " · " & Words.OfState(f), Tr("Found by: {0}", Words.OfMethod(f.Method)), Tr("Folder: {0}", ResultsView.FolderText(f))}
        If f.Modified.HasValue Then lines.Add(If(f.Method = Method.Contents, Tr("Taken: {0}", f.Modified.Value.ToString("g")), Tr("Changed: {0}", f.Modified.Value.ToLocalTime().ToString("g"))))
        If f.DeletedAt.HasValue Then lines.Add(Tr("Deleted: {0}", f.DeletedAt.Value.ToLocalTime().ToString("g")))
        If f.Extents.Length > 1 Then lines.Add(Tr("In {0} pieces", Fmt.Number(f.Extents.Length)))
        If f.Encrypted Then lines.Add(Tr("Encrypted by Windows (EFS): only its owner can open it"))
        _facts.Say(String.Join(vbLf, lines))
        Place()
        Dim shown As (Picture As Image, Text As String) = (Nothing, "")
        Try
            shown = Await Task.Run(Function() Load_(f))
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is ObjectDisposedException
        End Try
        If turn <> _turn OrElse IsDisposed Then
            shown.Picture?.Dispose()
            Return
        End If
        _picture.Image = shown.Picture
        _picture.Visible = shown.Picture IsNot Nothing
        _text.Text = shown.Text
        _text.Visible = shown.Picture Is Nothing AndAlso shown.Text <> ""
        Place()
    End Sub

    Private Shared Function Load_(f As FoundFile) As (Image, String)
        If f.State = State.Lost OrElse f.Size = 0 Then Return (Nothing, "")
        If {"jpg", "jpeg", "jfif", "png", "gif", "bmp", "tif", "tiff", "ico"}.Contains(f.Ext) AndAlso f.Size < 80000000 Then
            Try
                Using s = f.Open(), m As New MemoryStream()
                    s.CopyTo(m)
                    m.Position = 0
                    Using full = Image.FromStream(m)
                        Turn(full)
                        Dim k = Math.Min(1.0, 700.0 / Math.Max(full.Width, full.Height))
                        Return (New Bitmap(full, New Size(Math.Max(1, CInt(full.Width * k)), Math.Max(1, CInt(full.Height * k)))), "")
                    End Using
                End Using
            Catch ex As Exception When TypeOf ex Is ArgumentException OrElse TypeOf ex Is OutOfMemoryException OrElse TypeOf ex Is Runtime.InteropServices.ExternalException
                Return (Nothing, Tr("This picture is damaged."))
            End Try
        End If
        Dim head = f.Head(1024)
        If head.Length = 0 Then Return (Nothing, "")
        Dim odd = 0
        For Each b In head
            If b < 32 AndAlso b <> 9 AndAlso b <> 10 AndAlso b <> 13 Then odd += 1
        Next
        If odd = 0 Then
            Dim text_ = System.Text.Encoding.UTF8.GetString(head)
            If text_.Contains(ChrW(&HFFFD)) AndAlso text_.IndexOf(ChrW(&HFFFD)) < text_.Length - 3 Then text_ = System.Text.Encoding.Latin1.GetString(head)
            Return (Nothing, text_)
        End If
        Dim out As New System.Text.StringBuilder()
        For i = 0 To Math.Min(head.Length, 96) - 1 Step 6
            Dim n = Math.Min(6, head.Length - i)
            out.Append(String.Join(" ", head.AsSpan(i, n).ToArray().Select(Function(b) b.ToString("X2"))).PadRight(19))
            out.Append(New String(head.AsSpan(i, n).ToArray().Select(Function(b) If(b >= 32 AndAlso b < 127, ChrW(b), "."c)).ToArray())).Append(vbLf)
        Next
        Return (Nothing, out.ToString().TrimEnd())
    End Function

    ''' <summary>Photos taken with the phone upright.</summary>
    Private Shared Sub Turn(i As Image)
        If Not i.PropertyIdList.Contains(&H112) Then Return
        Dim v = i.GetPropertyItem(&H112).Value
        If v Is Nothing OrElse v.Length < 1 Then Return
        If v(0) = 6 Then i.RotateFlip(RotateFlipType.Rotate90FlipNone)
        If v(0) = 8 Then i.RotateFlip(RotateFlipType.Rotate270FlipNone)
        If v(0) = 3 Then i.RotateFlip(RotateFlipType.Rotate180FlipNone)
    End Sub

    Private Sub Place()
        Dim pad = Px(16), w = Math.Max(20, Width - pad * 2), y = pad
        If _picture.Visible Then
            Dim h = Math.Min(Px(230), Math.Max(Px(60), Height \ 2))
            _picture.SetBounds(pad, y, w, h) : y += h + Px(12)
        End If
        _name.SetBounds(pad, y, w, _name.HeightFor(w)) : y += _name.Height + Px(4)
        _facts.SetBounds(pad, y, w, Math.Max(1, Math.Min(_facts.HeightFor(w), Height - y - Px(4)))) : y += _facts.Height + Px(12)
        If _text.Visible Then _text.SetBounds(pad, y, w, Math.Max(1, Height - y - pad))
    End Sub
    Protected Overrides Sub OnClientSizeChanged(e As EventArgs)
        MyBase.OnClientSizeChanged(e)
        If _facts IsNot Nothing Then Place()
    End Sub
End Class

''' <summary>Where to save. Refuses the drive that is being searched, because saving there overwrites what is still to be found.</summary>
Public Class SaveDialog
    Inherits DialogBase
    Private ReadOnly _folder As New Field(Tr("Save to"))
    Public ReadOnly Property Folder As String
        Get
            Return _folder.Value.Trim()
        End Get
    End Property
    Public Sub New(count As Integer, size As Long, place_ As Place)
        MyBase.New(Tr("Recover {0} files ({1})", Fmt.Number(count), Fmt.Bytes(size)), 520)
        Dim browse As New FlatButton("", Look.Normal, "folder") With {.AccessibleName = Tr("Choose a folder")}, keep As New Tick(Tr("Put them in their original folders"), AppSettings.Current.KeepFolders)
        Dim ok As New FlatButton(Tr("Recover"), Look.Primary), no As New FlatButton(Tr("Cancel")), risk As New Tick(Tr("I have no other disk. Save there anyway."))
        Content.AddAll(New TextLine(Tr("Choose a folder on another drive, for example a USB disk."), Theme.Small, True), Labeled(Tr("Save to"), New Row(_folder, _folder, browse)), keep, risk)
        Content.Show_(risk, False)
        Finish(ok, no)
        AddHandler browse.Click, Sub()
                                     Dim f = Shell.PickFolder(Me, Tr("Save to"), Folder)
                                     If f <> "" Then _folder.Value = f
                                 End Sub
        AddHandler _folder.Box.TextChanged, Sub()
                                                Problem("")
                                                risk.Checked = False
                                                Content.Show_(risk, False)
                                                Arrange()
                                            End Sub
        AddHandler ok.Click, Sub()
                                 Dim problem_ = Check(Folder, size, place_)
                                 If problem_ = "same" Then
                                     If Not risk.Checked Then
                                         Problem(Tr("This is the drive the files were deleted from. Saving there can overwrite the very files you are looking for."))
                                         Content.Show_(risk, True)
                                         Arrange()
                                         Return
                                     End If
                                 ElseIf problem_ <> "" Then
                                     Problem(problem_)
                                     Arrange()
                                     Return
                                 End If
                                 AppSettings.Current.KeepFolders = keep.Checked
                                 AppSettings.Current.Save()
                                 DialogResult = DialogResult.OK
                                 Close()
                             End Sub
        AddHandler Shown, Sub() _folder.Box.Focus()
    End Sub

    Friend Shared Function Check(folder As String, size As Long, place_ As Place) As String
        If folder = "" OrElse Not Path.IsPathFullyQualified(folder) Then Return Tr("Choose a folder.")
        Try
            Dim root = Path.GetPathRoot(Path.GetFullPath(folder))
            If root.Length = 3 Then
                Dim d As New DriveInfo(root)
                If Not d.IsReady Then Return Tr("This drive is not available.")
                If d.AvailableFreeSpace < size + (1L << 20) Then Return Tr("There is not enough free space on {0}: {1} are needed.", root, Fmt.Bytes(size))
                If place_.Letter <> "" AndAlso root.StartsWith(place_.Letter, StringComparison.OrdinalIgnoreCase) Then Return "same"
                If place_.IsWhole AndAlso Devices.DiskOf(folder) = place_.DiskNumber Then Return "same"
            End If
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is ArgumentException OrElse TypeOf ex Is NotSupportedException
            Return ex.Message
        End Try
        Return ""
    End Function

    Friend Sub TryForTest(folder_ As String)
        _folder.Value = folder_
    End Sub
End Class
