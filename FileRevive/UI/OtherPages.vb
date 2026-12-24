Imports System.Collections.Generic
Imports System.Drawing
Imports System.IO
Imports System.Linq
Imports System.Threading.Tasks
Imports System.Windows.Forms

''' <summary>What was deleted and when, from the change journal of the drive that was searched.</summary>
Public Class HistoryPage
    Inherits Page
    Private ReadOnly _empty As New Card(New TextLine(Tr("No history yet"), Theme.Section), New TextLine(Tr("Search a drive first (Recover files). If it is an NTFS drive, Windows has noted the latest deletions there: names, folders and exact times, also of files that cannot be recovered any more."), Nothing, True))
    Private ReadOnly _view As New Panel With {.Dock = DockStyle.Fill, .Visible = False, .BackColor = Theme.Back}
    Private ReadOnly _title As New TextLine("", Theme.Section) With {.OneLine = True}
    Private ReadOnly _search As New Field(Tr("Search in names and folders")) With {.Width = Px(260)}
    Private ReadOnly _hint As New TextLine(Tr("Double-click a file that can be recovered to see it in the results."), Theme.Small, True)
    Private ReadOnly _list As DataList
    Private ReadOnly _top As Row
    Private ReadOnly _typing As New Timer With {.Interval = 250}
    Private _all As New List(Of Deletion)
    Private _shown As New List(Of Deletion)
    Public Event Wanted(f As FoundFile)

    Public Sub New()
        MyBase.New(Tr("Deletion history"), Tr("What was deleted from the drive, and when."))
        Content.AddAll(_empty)
        _search.Box.PlaceholderText = Tr("Search in names and folders")
        _list = New DataList(Tr("Deletion history"), New ListColumn(Tr("Deleted"), 170), New ListColumn(Tr("Name"), 200, fill_:=0.5), New ListColumn(Tr("Original folder"), 160, fill_:=0.5), New ListColumn(Tr("Can it be recovered?"), 170)) With {
            .Cells = AddressOf Cells, .Descending = True, .ColorOf = AddressOf ColorFor}
        _top = New Row(_title, _title, _search)
        _view.Controls.AddRange({_top, _list, _hint})
        Controls.Add(_view)
        AddHandler _view.Layout, Sub() Place()
        AddHandler _list.SortChanged, Sub() Refill()
        AddHandler _list.ItemActivate, Sub()
                                           Dim i = _list.SelectedIndices
                                           If i.Count > 0 AndAlso _shown(i(0)).File IsNot Nothing Then RaiseEvent Wanted(_shown(i(0)).File)
                                       End Sub
        AddHandler _search.Box.TextChanged, Sub()
                                                _typing.Stop()
                                                _typing.Start()
                                            End Sub
        AddHandler _typing.Tick, Sub()
                                     _typing.Stop()
                                     Refill()
                                 End Sub
    End Sub

    Private Sub Place()
        If _hint Is Nothing Then Return
        Dim pad = Px(20), w = _view.ClientSize.Width - pad * 2, hint = _hint.HeightFor(w)
        _top.SetBounds(pad, pad, w, Px(38))
        _hint.SetBounds(pad, _view.ClientSize.Height - Px(14) - hint, w, hint)
        _list.SetBounds(pad, pad + Px(52), w, Math.Max(Px(60), _hint.Top - pad - Px(64)))
    End Sub

    Public Sub Fill(job As ScanJob)
        _all = job.History
        _view.Visible = _all.Count > 0
        Content.Visible = _all.Count = 0
        AutoScroll = _all.Count = 0
        If _all.Count > 0 Then
            _view.BringToFront()
        End If
        _search.Value = ""
        _typing.Stop()
        Refill()
    End Sub

    Protected Overrides Sub OnClientSizeChanged(e As EventArgs)
        If _view IsNot Nothing AndAlso _view.Visible Then Return
        MyBase.OnClientSizeChanged(e)
    End Sub
    Public Overrides Sub Entered()
        If _all.Count > 0 Then _view.PerformLayout()
    End Sub

    Private Sub Refill()
        Dim words_ = _search.Value.Split(" "c, StringSplitOptions.RemoveEmptyEntries), by = StringComparer.CurrentCultureIgnoreCase
        Dim list = _all.Where(Function(d) words_.All(Function(w) d.Name.Contains(w, StringComparison.CurrentCultureIgnoreCase) OrElse d.Folder.Contains(w, StringComparison.CurrentCultureIgnoreCase)))
        Select Case _list.SortColumn
            Case 0 : list = list.OrderBy(Function(d) d.Time)
            Case 1 : list = list.OrderBy(Function(d) d.Name, by)
            Case 2 : list = list.OrderBy(Function(d) d.Folder, by)
            Case Else : list = list.OrderBy(Function(d) If(d.File Is Nothing, 9, CInt(d.File.State)))
        End Select
        If _list.Descending Then list = list.Reverse()
        Dim rows = list.ToList()
        _list.SetCount(0)
        _shown = rows
        _title.Say(Tr("{0} deletions", Fmt.Number(_all.Count)))
        _list.SetCount(_shown.Count)
    End Sub

    Private Function Cells(i As Integer) As String()
        Dim d = _shown(i)
        Return {d.Time.ToLocalTime().ToString("G"), d.Name, If(d.Folder = "", "\", d.Folder.Replace("?", Tr("Unknown folder"))), If(d.File Is Nothing OrElse d.File.State = State.Lost, Tr("Only the name is left"), Words.OfState(d.File))}
    End Function
    Private Function ColorFor(row As Integer, column As Integer) As Color
        If column = 0 Then Return Theme.Muted
        If column = 1 Then Return Theme.Fore
        If column <> 3 Then Return Color.Empty
        Dim f = _shown(row).File
        Return If(f Is Nothing OrElse f.State = State.Lost, Theme.Muted, If(f.State = State.Partial_, Theme.Warn, Theme.Good))
    End Function
End Class

''' <summary>Copies a whole disk into a file, to work on the copy: the first thing every laboratory does.</summary>
Public Class CopyPage
    Inherits Page
    Private ReadOnly _places As New PlaceList()
    Private ReadOnly _job As New JobCard()
    Private ReadOnly _start As New FlatButton(Tr("Choose where and start"), Look.Primary, "copy"), _search As New FlatButton(Tr("Search in this copy"), Look.Primary, "search")
    Private ReadOnly _searchCard As Card
    Private _busy, _loaded As Boolean
    Private _file As String = ""
    Public Event SearchWanted(path As String)

    Public Sub New()
        MyBase.New(Tr("Disk copy"), Tr("For a disk that is failing, or to work without touching the original."))
        Dim again As New FlatButton(Tr("Refresh"))
        _searchCard = New Card(New Row(Nothing, _search))
        Content.AddAll(_job, _searchCard,
                       New Card(New TextLine(Tr("What to copy"), Theme.Section), _places, Stack.Spaced(New Row(Nothing, _start, again), 4),
                                New TextLine(Tr("The copy is as large as the whole disk, free space included. Places the disk cannot read are tried piece by piece and become zeros. At the end you get the SHA-256, which proves later that the copy was not changed."), Theme.Small, True)))
        Content.Show_(_job, False)
        Content.Show_(_searchCard, False)
        AddHandler again.Click, Sub() LoadPlaces()
        AddHandler _places.Changed, Sub() _start.Enabled = _places.Current IsNot Nothing AndAlso Not _busy
        AddHandler _start.Click, Sub() AskAndStart()
        AddHandler _search.Click, Sub() RaiseEvent SearchWanted(_file)
        _start.Enabled = False
    End Sub

    Public Overrides ReadOnly Property IsBusy As Boolean
        Get
            Return _busy
        End Get
    End Property
    Public Overrides Sub Entered()
        If _loaded Then Return
        _loaded = True
        LoadPlaces()
    End Sub
    Private Async Sub LoadPlaces()
        Dim list = Await Task.Run(Function() Devices.Drives().Concat(Devices.Disks()).ToList())
        If IsDisposed Then Return
        _places.Fill(list)
        Arrange()
    End Sub

    Private Async Sub AskAndStart()
        Dim p = _places.Current
        If p Is Nothing Then Return
        Dim name_ = String.Concat((p.Title & " " & Date.Now.ToString("yyyy-MM-dd")).Split(Path.GetInvalidFileNameChars())).Replace("  ", " ")
        Dim target = Shell.PickSave(FindForm(), name_ & ".img")
        If target = "" Then Return
        If p.DiskNumber >= 0 AndAlso Devices.DiskOf(target) = p.DiskNumber Then
            AskDialog.Tell(FindForm(), Tr("Choose another disk"), Tr("The copy cannot go onto the disk that is being copied."))
            Return
        End If
        Await Copy(p, target)
    End Sub

    Friend Async Function Copy(p As Place, target As String) As Task
        _busy = True
        _start.Enabled = False
        Content.Show_(_searchCard, False)
        Content.Show_(_job, True)
        AutoScrollPosition = Point.Empty
        Dim cancel = _job.Start(Tr("Copying {0}...", p.Title)), bad = 0L
        Try
            Using source = p.Open()
                JobCard.CheckSpace(target, source.Length)
                Dim report = _job.Reporter(Tr("Copying {0}...", p.Title), source.Length)
                Dim hash = Await Task.Run(Function() Saver.CopyDisk(source, target, Sub(done) report.Report(done), cancel))
                bad = source.BadBytes
                File.WriteAllText(target & ".sha256.txt", hash & "  " & Path.GetFileName(target) & Environment.NewLine)
                _file = target
                _job.Done(Tr("The copy is ready"), "SHA-256: " & hash & If(bad > 0, vbLf & Tr("The disk could not read {0}; they are zeros in the copy.", Fmt.Bytes(bad)), ""), If(bad > 0, Theme.Warn, Theme.Good), target)
                Content.Show_(_searchCard, True)
            End Using
        Catch ex As OperationCanceledException
            _job.Done(Tr("Cancelled"), Tr("The half copy was removed."), Theme.Warn)
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            Log.Write("Disk copy failed", ex)
            _job.Done(Tr("The copy did not work"), ex.Message, Theme.Danger)
        Finally
            _busy = False
            If Not IsDisposed Then
                _start.Enabled = _places.Current IsNot Nothing
                Arrange()
            End If
        End Try
    End Function
End Class

''' <summary>The methods of the forensic laboratories in plain words, and what nobody can do.</summary>
Public Class MethodsPage
    Inherits Page
    Public Sub New()
        MyBase.New(Tr("Methods"), Tr("How forensic laboratories recover files, and what FileRevive does."))
        Content.AddAll(
            Item(Tr("1. Do not touch the original"), Tr("Investigators only read from a disk, and work on a copy with a checksum. FileRevive opens drives for reading only and can make such a copy (Disk copy).")),
            Item(Tr("2. The list of files"), Tr("Deleting only marks an entry as free. On NTFS, FAT and exFAT the entry with the name, the size and the places on the disk often survives, and tiny files are inside the entry itself.")),
            Item(Tr("3. The emptied Recycle Bin"), Tr("Files in the bin have random names. The small files that hold their real names and folders usually survive the emptying, so FileRevive puts them together again.")),
            Item(Tr("4. The journal of changes"), Tr("NTFS notes every deletion with its time. It shows what existed, even when the file itself is gone (Deletion history).")),
            Item(Tr("5. Snapshots"), Tr("Restore points hold older versions of the drive. Files that existed then and are missing now come back complete, even on an SSD.")),
            Item(Tr("6. Recognising by contents"), Tr("Photos, films, documents and archives have a fixed structure. The deep search follows it through the free space without any list, and steps over places that other files use. Names are lost, but photos are named by the date they were taken.")),
            Item(Tr("7. Traces from before a format"), Tr("A quick format leaves most of the old list of files and old partitions behind. The deep search collects those pieces, with names and folders.")),
            Item(Tr("What nobody can do"), Tr("Data that was really overwritten, or erased by an SSD after a deletion, cannot be brought back by software, and there is no public evidence that any agency can do it. That is why it matters to stop using the drive at once.")))
    End Sub
    Private Shared Function Item(title As String, text_ As String) As Card
        Return New Card(New TextLine(title, Theme.Section), New TextLine(text_)) With {.Gap = Px(6)}
    End Function
End Class
