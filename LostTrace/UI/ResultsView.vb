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
        _turn += 1
        _loading = False
        _list.SetCount(0)
        _files = New List(Of FoundFile)
        _shown = New List(Of FoundFile)
    End Sub

    Public Sub Fill(job As ScanJob, place_ As Place)
        _job = job
        _place = place_
        Fill(job.Files())
        If job.Notes.Count > 0 Then BeginInvoke(Sub() AskDialog.Tell(FindForm(), Tr("About this search"), String.Join(vbLf & vbLf, job.Notes)))
    End Sub

    Friend Sub Fill(files As List(Of FoundFile))
        _files = files
        _wanted = Nothing
        ' the latest deletions first, when their times are known
        _list.SortColumn = If(files.Any(Function(f) f.DeletedAt.HasValue), 3, 4)
        _list.Descending = False
        _kind.Value = ""
        _kind.Text = KindChoices()(0).Value
        _search.Value = ""
        _typing.Stop()
        Refill()
    End Sub

    Private _wanted As FoundFile
    Public Sub Reveal(f As FoundFile)
        If _loading Then
            _wanted = f
            Return
        End If
        _wanted = Nothing
        If Not _shown.Contains(f) Then
            _list.SetCount(0)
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
    Friend Sub SortForTest(column As Integer)
        _list.SortColumn = column
        Refill()
    End Sub
    Friend Sub SearchForTest(text_ As String)
        _search.Value = text_
    End Sub
    Friend Sub RefreshForTest()
        _list.Invalidate()
        ShowStatus()
    End Sub

    Private Function KindChoices() As List(Of KeyValuePair(Of String, String))
        Dim out As New List(Of KeyValuePair(Of String, String)) From {KeyValuePair.Create("", Tr("All kinds"))}
        For Each k In [Enum].GetValues(Of Kind)()
            out.Add(KeyValuePair.Create(CInt(k).ToString(), Words.OfKind(k) & " (" & Fmt.Number(_counts(CInt(k))) & ")"))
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

    Private _turn As Integer
    Private _counts As Integer() = New Integer(5) {}
    Private _loading As Boolean
    Friend ReadOnly Property IsLoading As Boolean
        Get
            Return _loading
        End Get
    End Property

    ''' <summary>Filters and sorts away from the window: a system drive easily has more than a million deleted entries.</summary>
    Private Async Sub Refill()
        _turn += 1
        Dim turn = _turn, files = _files, column = _list.SortColumn, down = _list.Descending
        Dim words_ = _search.Value.Split(" "c, StringSplitOptions.RemoveEmptyEntries), kind_ = If(_kind.Value = "", -1, Integer.Parse(_kind.Value))
        _loading = True
        If files.Count > 100000 Then _status.Say(Tr("Sorting {0} files...", Fmt.Number(files.Count)), Color.Empty)
        Dim done = Await Task.Run(Function() Arrange_(files, words_, kind_, column, down))
        If turn <> _turn OrElse IsDisposed Then Return
        _loading = False
        _counts = done.Counts
        ' first empty, then the new rows: the list must never ask for a row that is not there any more
        _list.SetCount(0)
        _shown = done.Files
        _list.ShowColumn(3, _shown.Any(Function(f) f.DeletedAt.HasValue))
        _list.SetCount(_shown.Count)
        If _shown.Count > 0 Then _list.EnsureVisible(0)
        _preview.Display(Nothing)
        ShowStatus()
        If _wanted IsNot Nothing Then Reveal(_wanted)
    End Sub

    Private Shared Function Arrange_(files As List(Of FoundFile), words_ As String(), kind_ As Integer, column As Integer, down As Boolean) As (Files As List(Of FoundFile), Counts As Integer())
        Dim counts(5) As Integer, out As New List(Of FoundFile)
        For Each f In files
            If Not IsAllowed(f) Then Continue For
            counts(CInt(f.Kind)) += 1
            If kind_ >= 0 AndAlso CInt(f.Kind) <> kind_ Then Continue For
            If words_.Length > 0 AndAlso Not words_.All(Function(w) f.Name.Contains(w, StringComparison.CurrentCultureIgnoreCase) OrElse f.Folder.Contains(w, StringComparison.CurrentCultureIgnoreCase)) Then Continue For
            out.Add(f)
        Next
        ' comparing by the rules of a language takes many times longer
        Dim by As StringComparer = If(out.Count > 100000, StringComparer.OrdinalIgnoreCase, StringComparer.CurrentCultureIgnoreCase)
        Dim compare As Comparison(Of FoundFile)
        Select Case column
            Case 0 : compare = Function(a, b) by.Compare(a.Name, b.Name)
            Case 1 : compare = Function(a, b)
                                   Dim c = by.Compare(a.Folder, b.Folder)
                                   Return If(c <> 0, c, by.Compare(a.Name, b.Name))
                               End Function
            Case 2 : compare = Function(a, b) a.Size.CompareTo(b.Size)
            Case 3 : compare = Function(a, b)
                                   Dim c = Date.Compare(If(b.DeletedAt, Date.MinValue), If(a.DeletedAt, Date.MinValue))
                                   Return If(c <> 0, c, CInt(a.State).CompareTo(CInt(b.State)))
                               End Function
            Case Else : compare = Function(a, b)
                                      Dim c = CInt(a.State).CompareTo(CInt(b.State))
                                      If c = 0 Then c = a.Reused.CompareTo(b.Reused)
                                      If c = 0 Then c = CInt(a.Method).CompareTo(CInt(b.Method))
                                      If c = 0 Then c = by.Compare(a.Folder, b.Folder)
                                      Return If(c <> 0, c, by.Compare(a.Name, b.Name))
                                  End Function
        End Select
        out.Sort(compare)
        If down Then out.Reverse()
        Return (out, counts)
    End Function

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
        Dim pad = Px(20), w = ClientSize.Width - pad * 2, h = Px(38), side = Math.Clamp(CInt(w * 0.32), Px(250), Px(520)), y = pad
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
