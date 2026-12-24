Imports System.Collections.Generic
Imports System.Drawing
Imports System.IO
Imports System.Linq
Imports System.Threading
Imports System.Threading.Tasks
Imports System.Windows.Forms

''' <summary>Choose a drive, search it, look at what was found and save it somewhere else.</summary>
Public Class RecoverPage
    Inherits Page

    Private ReadOnly _places As New PlaceList()
    Private ReadOnly _wholeTick As New Tick(Tr("Show whole disks too, for lost partitions and drives Windows cannot open"))
    Private ReadOnly _where, _how, _running As Card
    Private ReadOnly _mode As Choices
    Private ReadOnly _modeText As New TextLine("", Theme.Small, True)
    Private ReadOnly _snapshots As New Tick(Tr("Look into the snapshots Windows keeps (restore points)"), True)
    Private ReadOnly _kindTicks As New List(Of Tick)
    Private ReadOnly _kindStack As Stack
    Private ReadOnly _warning As New TextLine("", Theme.Small)
    Private ReadOnly _start As New FlatButton(Tr("Start the search"), Look.Primary, "search")
    Private ReadOnly _phase As New TextLine("", Theme.Bold), _count As New TextLine("", Theme.Small, True), _bar As New Progress_(), _stop As New FlatButton(Tr("Stop and show what was found"))
    Private ReadOnly _results As New ResultsView() With {.Dock = DockStyle.Fill, .Visible = False}
    Private ReadOnly _timer As New System.Windows.Forms.Timer With {.Interval = 200}
    Private _deep As Boolean
    Private _images As New List(Of Place)
    Private _source As CancellationTokenSource
    Private _job As ScanJob
    Private _loaded As Boolean

    Public Event Finished(job As ScanJob)

    Public Sub New()
        MyBase.New(Tr("Recover files"), Tr("FileRevive only reads the drive you search."))
        Dim open_ As New FlatButton(Tr("Open a disk copy..."), Look.Normal, "copy"), again As New FlatButton(Tr("Refresh"))
        AddHandler open_.Click, Sub()
                                    Dim f = Shell.PickImage(FindForm())
                                    If f <> "" Then UseImage(f)
                                End Sub
        AddHandler again.Click, Sub() LoadPlaces()
        AddHandler _wholeTick.Changed, Sub() LoadPlaces()
        AddHandler _places.Changed, Sub() ShowChoice()
        _where = New Card(New TextLine(Tr("Where were the files?"), Theme.Section), _places, _wholeTick, New Row(Nothing, open_, again))

        _mode = New Choices(0, Tr("Quick search"), Tr("Deep search"))
        AddHandler _mode.Changed, Sub(i)
                                      _deep = i = 1
                                      ShowChoice()
                                  End Sub
        For Each k In {Kind.Photo, Kind.Video, Kind.Sound, Kind.Document, Kind.Archive, Kind.Other}
            _kindTicks.Add(New Tick(If(k = Kind.Other, Tr("Programs and databases"), Words.OfKind(k)), k <> Kind.Other) With {.Tag = k, .Width = Px(230)})
        Next
        For Each t In _kindTicks
            t.Height = t.HeightFor(t.Width)
        Next
        _kindStack = New Stack(New TextLine(Tr("Recognise by contents"), Theme.Bold), New Row(Nothing, _kindTicks.ToArray())) With {.Gap = Px(6)}
        _how = New Card(New TextLine(Tr("How to search"), Theme.Section), New Row(_mode, _mode, _start), _modeText, _warning, _kindStack, _snapshots)
        _running = New Card(_phase, _bar, _count, New Row(Nothing, _stop))
        Content.AddAll(_running, _where, _how)
        Content.Show_(_running, False)
        Controls.Add(_results)
        AddHandler _start.Click, Sub() Start(_places.Current)
        AddHandler _stop.Click, Sub()
                                    _stop.Enabled = False
                                    _source?.Cancel()
                                End Sub
        AddHandler _timer.Tick, Sub() ShowProgress()
        AddHandler _results.BackClicked, Sub() ShowResults(False)
        ShowChoice()
    End Sub

    Public ReadOnly Property Results As ResultsView
        Get
            Return _results
        End Get
    End Property

    Public ReadOnly Property HasResults As Boolean
        Get
            Return _job IsNot Nothing AndAlso _job.Count > 0
        End Get
    End Property

    Public Overrides ReadOnly Property IsBusy As Boolean
        Get
            Return _source IsNot Nothing OrElse _results.IsSaving
        End Get
    End Property

    Public Overrides Sub Entered()
        If _loaded Then Return
        _loaded = True
        LoadPlaces()
    End Sub

    Private Async Sub LoadPlaces()
        Dim whole = _wholeTick.Checked
        ' a sleeping or damaged disk can take a while to answer
        Dim list = Await Task.Run(Function() Devices.Drives().Concat(If(whole, Devices.Disks(), New List(Of Place))).ToList())
        If IsDisposed Then Return
        _places.Fill(list.Concat(_images).ToList())
        Arrange()
    End Sub

    Public Sub UseImage(file_ As String)
        Dim p = _images.FirstOrDefault(Function(x) x.Image.Equals(file_, StringComparison.OrdinalIgnoreCase))
        If p Is Nothing Then
            p = New Place With {.Image = file_, .Title = Path.GetFileName(file_), .Size = New FileInfo(file_).Length}
            p.Detail = Tr("Disk copy") & " · " & Fmt.Bytes(p.Size)
            _images.Add(p)
        End If
        ShowResults(False)
        _places.Fill(_places.Controls.OfType(Of PlaceRow)().Select(Function(r) r.Place).Where(Function(x) x.Image = "").Concat(_images).ToList())
        _places.Choose(p)
    End Sub

    Private Sub ShowChoice()
        Dim p = _places.Current
        _modeText.Say(If(_deep, Tr("Everything of the quick search, and then all the free space is read piece by piece. Finds files after a format too. It takes as long as reading the whole drive: minutes for a USB stick, hours for a large hard disk."),
                         Tr("Reads the drive's own lists: deleted entries, the journal of changes, the Recycle Bin that was emptied. Keeps names and folders and takes from seconds to a few minutes.")))
        _how.Show_(_kindStack, _deep)
        _how.Show_(_snapshots, p IsNot Nothing AndAlso p.Letter <> "")
        Dim warn = ""
        If p IsNot Nothing AndAlso p.Trims Then warn = Tr("This is an SSD that erases deleted files by itself, usually within minutes. Snapshots and very recent deletions have the best chance.")
        If p IsNot Nothing AndAlso p.Letter <> "" AndAlso p.Letter.Equals(Path.GetPathRoot(Environment.SystemDirectory).TrimEnd("\"c), StringComparison.OrdinalIgnoreCase) Then
            warn = (warn & " " & Tr("Windows writes to this drive all the time: use the PC as little as possible until the files are saved.")).Trim()
        End If
        _warning.Say(warn, Theme.Warn)
        _how.Show_(_warning, warn <> "")
        _start.Enabled = p IsNot Nothing AndAlso _source Is Nothing
        Arrange()
    End Sub

    Public Sub ChooseDeep()
        _mode.Pick(1)
    End Sub

    Private Sub ShowResults(on_ As Boolean)
        AutoScrollPosition = Point.Empty
        Content.Visible = Not on_
        _results.Visible = on_
        AutoScroll = Not on_
        If on_ Then
            _results.BringToFront()
            PerformLayout()
        Else
            Arrange()
        End If
    End Sub

    Protected Overrides Sub OnClientSizeChanged(e As EventArgs)
        If _results IsNot Nothing AndAlso _results.Visible Then Return
        MyBase.OnClientSizeChanged(e)
    End Sub

    Public Async Function Start(p As Place) As Task
        If p Is Nothing OrElse _source IsNot Nothing Then Return
        Dim options As New ScanOptions With {.Deep = _deep, .Kinds = New HashSet(Of Kind)(_kindTicks.Where(Function(t) t.Checked).Select(Function(t) CType(t.Tag, Kind)))}
        If p.Letter <> "" AndAlso _snapshots.Checked Then options.Snapshots = Function() Devices.Snapshots(p.Letter)
        Dim job As ScanJob
        Try
            job = New ScanJob(p.Open(), options)
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            AskDialog.Tell(FindForm(), Tr("This drive cannot be read"), ex.Message)
            Return
        End Try
        _source = New CancellationTokenSource()
        _results.Clear()
        _job?.Dispose()
        _job = job
        Log.Write("Search started: " & p.Title & If(_deep, " (deep)", " (quick)"))
        _stop.Enabled = True
        _where.Enabled = False
        _how.Enabled = False
        Content.Show_(_running, True)
        Content.Show_(_where, False)
        Content.Show_(_how, False)
        ShowProgress()
        _timer.Start()
        Dim problem = ""
        Try
            Await Task.Run(Sub() job.Run(_source.Token))
        Catch ex As Exception
            Log.Write("The search stopped", ex, True)
            problem = ex.Message
        End Try
        _timer.Stop()
        _source.Dispose()
        _source = Nothing
        If IsDisposed Then Return
        Log.Write("Search finished: " & job.Count & " files, " & job.SystemName)
        _where.Enabled = True
        _how.Enabled = True
        Content.Show_(_running, False)
        Content.Show_(_where, True)
        Content.Show_(_how, True)
        ShowChoice()
        If problem <> "" Then AskDialog.Tell(FindForm(), Tr("The search stopped early"), problem)
        _results.Fill(job, p)
        ShowResults(True)
        RaiseEvent Finished(job)
    End Function

    Private Sub ShowProgress()
        If _job Is Nothing Then Return
        If _job.Phase <> "" Then _phase.Say(_job.Phase)
        _bar.Value = _job.Progress
        _count.Say(Tr("{0} files found so far", Fmt.Number(_job.Count)) & " · " & CInt(Math.Min(1, _job.Progress) * 100) & "%")
    End Sub

    ''' <summary>From the history: shows one file in the results.</summary>
    Public Sub Reveal(f As FoundFile)
        ShowResults(True)
        _results.Reveal(f)
    End Sub

    Protected Overrides Sub Dispose(disposing As Boolean)
        If disposing Then
            _timer.Dispose()
            _source?.Cancel()
            If _source Is Nothing Then _job?.Dispose()
        End If
        MyBase.Dispose(disposing)
    End Sub
End Class
