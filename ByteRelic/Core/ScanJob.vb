Imports System.Collections.Generic
Imports System.IO
Imports System.Linq
Imports System.Threading

Public Class ScanOptions
    ''' <summary>Read all the free space and recognise files by their contents.</summary>
    Public Property Deep As Boolean
    ''' <summary>Opens the snapshots of the drive, newest first. Windows only.</summary>
    Public Property Snapshots As Func(Of List(Of (Source As BlockSource, Time As Date))) = Nothing
    ''' <summary>Kinds to recognise by contents.</summary>
    Public Property Kinds As New HashSet(Of Kind)({Kind.Photo, Kind.Video, Kind.Sound, Kind.Document, Kind.Archive})
End Class

''' <summary>A whole search on a drive, a disk or a disk copy, with all the methods one after the other.</summary>
Public Class ScanJob
    Implements IDisposable

    Private ReadOnly _source As BlockSource
    Private ReadOnly _options As ScanOptions
    Private ReadOnly _lock As New Object()
    Private ReadOnly _files As New List(Of FoundFile)
    Private ReadOnly _history As New List(Of Deletion)
    Private ReadOnly _opened As New List(Of BlockSource)
    Private _phase As String = ""

    ''' <summary>0 to 1 for the step that runs now.</summary>
    Public Property Progress As Double
    Public ReadOnly Property Notes As New List(Of String)
    Public ReadOnly Property SystemName As String = ""
    Public Property Cancelled As Boolean

    Public Sub New(source As BlockSource, options As ScanOptions)
        _source = source
        _options = options
    End Sub

    Public ReadOnly Property Source As BlockSource
        Get
            Return _source
        End Get
    End Property
    Public ReadOnly Property Phase As String
        Get
            Return _phase
        End Get
    End Property
    Public ReadOnly Property Count As Integer
        Get
            SyncLock _lock
                Return _files.Count
            End SyncLock
        End Get
    End Property
    Public ReadOnly Property History As List(Of Deletion)
        Get
            Return _history
        End Get
    End Property
    Public Function Files() As List(Of FoundFile)
        SyncLock _lock
            Return _files.ToList()
        End SyncLock
    End Function

    Private Sub Found(f As FoundFile)
        SyncLock _lock
            _files.Add(f)
        End SyncLock
    End Sub
    Private Sub Begin(phase_ As String)
        Progress = 0
        _phase = phase_
    End Sub
    Private Sub Report(value As Double)
        Progress = value
    End Sub

    Public Sub Run(cancel As CancellationToken)
        Dim fs = FileSystem.Detect(_source)
        If fs IsNot Nothing Then
            _SystemName = fs.Title
            Volume(fs, cancel, True)
        Else
            Dim parts = Partitions.List(_source), systems As New List(Of String), at = 0L
            For Each p In parts
                If cancel.IsCancellationRequested Then Exit For
                If FileSystem.IsBitLocker(p) Then
                    Notes.Add(Tr("Partition {0} is encrypted with BitLocker. Search its drive letter instead, while it is unlocked.", p.Name))
                    Continue For
                End If
                Dim inner = FileSystem.Detect(p)
                If inner IsNot Nothing Then
                    systems.Add(inner.Title)
                    Volume(inner, cancel, True)
                ElseIf _options.Deep Then
                    Raw(p, cancel)
                End If
            Next
            _SystemName = String.Join(", ", systems.Distinct())
            If _options.Deep Then
                If parts.Count = 0 Then
                    Raw(_source, cancel)
                Else
                    ' between and behind the partitions, where a deleted partition may have been
                    For Each p In parts.Concat({New SliceSource(_source, _source.Length, 0, "")})
                        If p.Start - at > 2097152 Then Raw(New SliceSource(_source, at, p.Start - at, ""), cancel)
                        at = Math.Max(at, p.Start + p.Length)
                    Next
                End If
            ElseIf systems.Count = 0 Then
                If FileSystem.IsBitLocker(_source) Then
                    Notes.Add(Tr("This drive is locked with BitLocker. Unlock it in Windows first."))
                Else
                    Notes.Add(Tr("No list of files can be read here (damaged, formatted with another system, or empty). A deep search can still find files."))
                End If
            End If
        End If
        Cancelled = cancel.IsCancellationRequested
        If _source.BadBytes > 0 Then Notes.Add(Tr("The disk could not read {0}. Make a copy of it before anything else.", Fmt.Bytes(_source.BadBytes)))
        _phase = ""
    End Sub

    Private Sub Volume(fs As FileSystem, cancel As CancellationToken, main As Boolean)
        Dim ntfs = TryCast(fs, NtfsVolume), before = Count
        Begin(Tr("Reading the list of files..."))
        fs.FindDeleted(AddressOf Report, AddressOf Found, cancel)
        If ntfs IsNot Nothing Then
            Begin(Tr("Reading the journal of changes..."))
            _history.AddRange(ntfs.ReadJournal(AddressOf Report, cancel))
        End If
        CheckContents(before, cancel)
        If main AndAlso ntfs IsNot Nothing AndAlso _options.Snapshots IsNot Nothing Then Snapshots(ntfs, cancel)
        If _options.Deep AndAlso main Then
            Dim free = fs.FreeSpace()
            before = Count
            Sweep(fs.Source, If(free, {New Extent(0, fs.Source.Length)}.ToList()), ntfs, Nothing, cancel)
            If ntfs IsNot Nothing Then
                For Each f In ntfs.FinishOld()
                    Found(f)
                Next
                CheckContents(before, cancel)
                DropDoubles()
            End If
        End If
    End Sub

    ''' <summary>A place without a file system: contents, old entries and the starts of lost partitions.</summary>
    Private Sub Raw(source As BlockSource, cancel As CancellationToken)
        If cancel.IsCancellationRequested Then Return
        Dim lost As New List(Of SliceSource), before = Count
        Sweep(source, {New Extent(0, source.Length)}.ToList(), Nothing, lost, cancel)
        For Each p In lost
            If cancel.IsCancellationRequested Then Exit For
            Dim fs = FileSystem.Detect(p)
            If fs Is Nothing Then Continue For
            Notes.Add(Tr("Found a lost partition: {0}, {1}.", fs.Title, Fmt.Bytes(p.Length)))
            Volume(fs, cancel, False)
        Next
        If lost.Count > 0 Then DropDoubles()
    End Sub

    ''' <summary>Looks at the first bytes of every file, in the order they lie on the disk.</summary>
    Private Sub CheckContents(from As Integer, cancel As CancellationToken)
        Begin(Tr("Checking what is left of each file..."))
        Dim list = Files().Skip(from).Where(Function(f) f.Method <> Method.Contents).OrderBy(Function(f) If(f.Extents.Length = 0, -1L, f.Extents(0).Offset)).ToList()
        For i = 0 To list.Count - 1
            If cancel.IsCancellationRequested Then Return
            Try
                Signatures.Check(list(i))
            Catch ex As IOException
                list(i).State = State.Partial_
            End Try
            If (i And 63) = 0 Then Report(i / list.Count)
        Next
    End Sub

    Private Sub Snapshots(today As NtfsVolume, cancel As CancellationToken)
        Begin(Tr("Looking into the snapshots of Windows..."))
        Dim list = _options.Snapshots.Invoke(), known As New HashSet(Of String)
        For Each s In list
            _opened.Add(s.Source)
        Next
        For Each s In list
            If cancel.IsCancellationRequested Then Return
            Dim fs = NtfsVolume.TryOpen(s.Source)
            If fs Is Nothing Then Continue For
            Begin(Tr("Looking into the snapshot of {0}...", s.Time.ToLocalTime().ToString("g")))
            fs.FindMissing(today, AddressOf Report, Sub(f)
                                                        If f.State <> State.Lost AndAlso known.Add(f.RecordNumber & "|" & f.Sequence & "|" & f.Name) Then Found(f)
                                                    End Sub, cancel)
        Next
    End Sub

    ' ---------- reading everything ----------

    Private Sub Sweep(source As BlockSource, places As List(Of Extent), ntfs As NtfsVolume, lost As List(Of SliceSource), cancel As CancellationToken)
        Begin(Tr("Reading the disk piece by piece..."))
        Dim view As New JoinedSource(source, places), reader As New Reader(view), total = view.Length
        Dim piece = 4194304, buffer(piece + 511) As Byte, skipTo = 0L, starts As New HashSet(Of Long)
        For Each f In Files()
            If f.Source Is source AndAlso f.Extents.Length > 0 AndAlso f.State <> State.Lost Then starts.Add(f.Extents(0).Offset)
        Next
        Dim record = If(ntfs Is Nothing, 1024, ntfs.RecordSize), numbers As New Dictionary(Of Kind, Integer)
        For at = 0L To total - 1 Step piece
            If cancel.IsCancellationRequested Then Return
            Array.Clear(buffer, 0, buffer.Length)
            Dim n = view.ReadAt(at, buffer, 0, CInt(Math.Min(buffer.Length, total - at)))
            For i = 0 To Math.Min(n, piece) - 1 Step 512
                Dim first = buffer(i)
                If first = &H46 AndAlso ntfs IsNot Nothing AndAlso Has(buffer, i, "FILE") Then
                    Dim place = view.Map(at + i, 1)(0).Offset
                    If Not ntfs.IsInTable(place) Then
                        Dim r = NtfsRecord.Parse(view.Read(at + i, record), 0, record, ntfs.ClusterSize)
                        If r IsNot Nothing Then ntfs.AddOld(r)
                    End If
                    Continue For
                End If
                If lost IsNot Nothing AndAlso (first = &HEB OrElse first = &HE9) AndAlso buffer(i + 510) = &H55 AndAlso buffer(i + 511) = &HAA Then LostPartition(source, at + i, buffer, i, lost)
                If at + i < skipTo OrElse Not Carver.MayStart(buffer, i) Then Continue For
                Dim c As Carved = Nothing
                Try
                    c = Carver.Recognise(reader, at + i)
                Catch ex As Exception When TypeOf ex Is ArgumentException OrElse TypeOf ex Is IndexOutOfRangeException OrElse TypeOf ex Is OverflowException
                    ' damaged data that looked like a file
                End Try
                If c Is Nothing Then Continue For
                Dim kind_ = Kinds.Of_(c.Ext)
                If c.Complete Then skipTo = at + i + c.Size
                If Not _options.Kinds.Contains(kind_) Then Continue For
                Dim parts = view.Map(at + i, c.Size)
                If starts.Contains(parts(0).Offset) Then Continue For      ' already found with its name
                Dim number = 0
                numbers.TryGetValue(kind_, number)
                numbers(kind_) = number + 1
                Found(New FoundFile With {.Name = NameFor(kind_, number + 1, c), .Size = c.Size, .Method = Method.Contents, .State = If(c.Complete, State.Excellent, State.Partial_),
                                          .Extents = parts, .Source = source, .Modified = c.Taken, .Created = c.Taken, .ClusterSize = 512})
            Next
            Report((at + piece) / total)
        Next
    End Sub

    Private Shared Function NameFor(k As Kind, number As Integer, c As Carved) As String
        Dim word = {Tr("Photo"), Tr("Video"), Tr("Sound"), Tr("Document"), Tr("Archive"), Tr("File")}(CInt(k))
        Return word & " " & If(c.Taken.HasValue, c.Taken.Value.ToString("yyyy-MM-dd HH.mm.ss"), number.ToString("00000")) & "." & c.Ext
    End Function

    Private Shared Sub LostPartition(source As BlockSource, at As Long, b As Byte(), i As Integer, lost As List(Of SliceSource))
        Dim size = 0L, sector = CLng(U16(b, i + 11))
        If Has(b, i + 3, "NTFS    ") Then
            size = I64(b, i + 40) * sector
        ElseIf Has(b, i + 3, "EXFAT   ") Then
            size = I64(b, i + 72) << b(i + 108)
        ElseIf Has(b, i + 82, "FAT32") Then
            size = U32(b, i + 32) * sector
        End If
        If size <= 1048576 OrElse size > (1L << 50) Then Return
        ' NTFS keeps a copy of this sector behind its end
        For Each start In {at, at - size}
            If start < 0 OrElse lost.Any(Function(p) at >= p.Start AndAlso at <= p.Start + p.Length) Then Continue For
            Dim part As New SliceSource(source, start, size + 512, "")
            If FileSystem.Detect(part) IsNot Nothing Then
                lost.Add(part)
                Return
            End If
        Next
    End Sub

    ''' <summary>A file found by its contents and also in an old list of files: the one with the name stays.</summary>
    Private Sub DropDoubles()
        SyncLock _lock
            Dim named As New HashSet(Of Long)
            For Each f In _files
                If f.Method <> Method.Contents AndAlso f.State <> State.Lost AndAlso f.Extents.Length > 0 Then named.Add(PlaceOf(f))
            Next
            _files.RemoveAll(Function(f) f.Method = Method.Contents AndAlso named.Contains(PlaceOf(f)))
        End SyncLock
    End Sub
    Private Function PlaceOf(f As FoundFile) As Long
        Dim start = f.Extents(0).Offset, s = TryCast(f.Source, SliceSource)
        Return If(f.Method = Method.Snapshot, -1L - start, start + If(s Is Nothing, 0, s.Start))
    End Function

    Public Sub Dispose() Implements IDisposable.Dispose
        For Each s In _opened
            s.Dispose()
        Next
        _source.Dispose()
    End Sub
End Class
