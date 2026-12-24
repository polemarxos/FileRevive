Imports System.Collections.Generic
Imports System.IO
Imports System.Linq
Imports System.Threading

''' <summary>A $DATA attribute, or one part of it.</summary>
Public Class NtfsData
    Public Name As String = ""
    Public Resident As Byte()
    Public FirstVcn As Long
    Public Size As Long
    Public Written As Long
    Public Flags As Integer
    Public UnitShift As Integer
    Public Runs As List(Of Extent)
End Class

''' <summary>One entry of the master file table.</summary>
Public Class NtfsRecord
    Public Number As Long = -1
    Public Sequence As Integer
    Public InUse, IsFolder As Boolean
    ''' <summary>For an extension record: the entry it belongs to.</summary>
    Public BaseNumber As Long
    Public BaseSequence As Integer
    Public Name As String = ""
    Public Parent As Long = -1
    Public ParentSequence As Integer
    Public NameSize As Long
    Public Created, Modified As Date?
    Public HasList As Boolean
    ''' <summary>Where the parts of the entry are, from its attribute list: record numbers.</summary>
    Public Data As New List(Of NtfsData)

    ''' <summary>Reads an entry; Nothing when it is damaged. It is repaired in place (the last two bytes of every sector).</summary>
    Public Shared Function Parse(b As Byte(), at As Integer, size As Integer, clusterSize As Integer) As NtfsRecord
        If at + size > b.Length OrElse Not Has(b, at, "FILE") Then Return Nothing
        Dim usa = U16(b, at + 4), n = U16(b, at + 6)
        If usa < 40 OrElse n < 2 OrElse n > size \ 512 + 1 OrElse usa + n * 2 > 510 Then Return Nothing
        For i = 1 To n - 1
            Dim tail = at + i * 512 - 2
            If b(tail) <> b(at + usa) OrElse b(tail + 1) <> b(at + usa + 1) Then Return Nothing
        Next
        For i = 1 To n - 1
            Dim tail = at + i * 512 - 2
            b(tail) = b(at + usa + i * 2)
            b(tail + 1) = b(at + usa + i * 2 + 1)
        Next
        Dim r As New NtfsRecord With {.Sequence = U16(b, at + 16), .InUse = (b(at + 22) And 1) <> 0, .IsFolder = (b(at + 22) And 2) <> 0,
                                      .BaseNumber = I64(b, at + 32) And &HFFFFFFFFFFFFL, .BaseSequence = U16(b, at + 38)}
        If usa >= 48 Then r.Number = U32(b, at + 44)
        Dim p = at + U16(b, at + 20), ends = at + CInt(Math.Min(size, Math.Max(0L, U32(b, at + 24)))), nameRank = -1
        While p + 16 <= ends
            Dim type = U32(b, p), length = U32(b, p + 4)
            If type = &HFFFFFFFFL OrElse length < 16 OrElse p + length > ends Then Exit While
            Dim resident = b(p + 8) = 0, nameLength = CInt(b(p + 9))
            Dim body = p + U16(b, p + 20), bodyLength = If(resident, U32(b, p + 16), 0L)
            If resident AndAlso body + bodyLength > p + length Then bodyLength = -1
            Select Case type
                Case &H10
                    If bodyLength >= 32 Then
                        r.Created = FileTime(I64(b, body))
                        r.Modified = FileTime(I64(b, body + 8))
                    End If
                Case &H20
                    r.HasList = True
                Case &H30
                    If bodyLength >= 66 Then
                        Dim chars = CInt(b(body + 64)), space = b(body + 65)
                        ' the short DOS name (2) only when there is no other
                        Dim rank = If(space = 2, 0, 1)
                        If 66 + chars * 2 <= bodyLength AndAlso chars > 0 AndAlso rank > nameRank Then
                            nameRank = rank
                            r.Name = Text.Encoding.Unicode.GetString(b, body + 66, chars * 2)
                            r.Parent = I64(b, body) And &HFFFFFFFFFFFFL
                            r.ParentSequence = U16(b, body + 6)
                            r.NameSize = I64(b, body + 48)
                            If r.Modified Is Nothing Then r.Modified = FileTime(I64(b, body + 16))
                            If r.Created Is Nothing Then r.Created = FileTime(I64(b, body + 8))
                        End If
                    End If
                Case &H80, &HB0
                    If bodyLength >= 0 Then
                        Dim d As New NtfsData With {.Flags = U16(b, p + 12)}
                        If type = &HB0 Then d.Name = "$BITMAP"
                        If nameLength > 0 AndAlso U16(b, p + 10) + nameLength * 2 <= length Then d.Name = Text.Encoding.Unicode.GetString(b, p + U16(b, p + 10), nameLength * 2)
                        If resident Then
                            d.Resident = b.AsSpan(body, CInt(bodyLength)).ToArray()
                            d.Size = bodyLength
                            d.Written = bodyLength
                        ElseIf length >= 64 Then
                            d.FirstVcn = I64(b, p + 16)
                            If d.FirstVcn = 0 Then
                                d.Size = I64(b, p + 48)
                                d.Written = I64(b, p + 56)
                            End If
                            d.UnitShift = U16(b, p + 34)
                            d.Runs = ReadRuns(b, p + U16(b, p + 32), CInt(p + length), clusterSize)
                        End If
                        If d.Resident IsNot Nothing OrElse d.Runs IsNot Nothing Then r.Data.Add(d)
                    End If
            End Select
            p += CInt(length)
        End While
        Return r
    End Function

    Private Shared Function ReadRuns(b As Byte(), p As Integer, ends As Integer, clusterSize As Integer) As List(Of Extent)
        Dim out As New List(Of Extent), lcn = 0L
        While p < ends AndAlso b(p) <> 0
            Dim nl = b(p) And 15, no = b(p) >> 4
            p += 1
            If nl = 0 OrElse nl > 8 OrElse no > 8 OrElse p + nl + no > ends Then Return out
            Dim count = 0L, delta = 0L
            For i = 0 To nl - 1
                count = count Or (CLng(b(p + i)) << (8 * i))
            Next
            p += nl
            For i = 0 To no - 1
                delta = delta Or (CLng(b(p + i)) << (8 * i))
            Next
            If no > 0 AndAlso no < 8 AndAlso (b(p + no - 1) And &H80) <> 0 Then delta = delta Or (-1L << (8 * no))
            p += no
            If count <= 0 OrElse count > (1L << 40) Then Return out
            lcn += delta
            If no > 0 AndAlso (lcn < 0 OrElse lcn > (1L << 44)) Then Return out
            out.Add(New Extent(If(no = 0, -1L, lcn * clusterSize), count * clusterSize))
        End While
        Return out
    End Function
End Class

Public Class NtfsVolume
    Inherits FileSystem

    Private _mft As JoinedSource
    Private _mftParts As Extent()
    Private _recordSize As Integer
    Private _map As ClusterMap
    ''' <summary>Folders and other entries by number: name, parent and sequence, for the paths.</summary>
    Private ReadOnly _folders As New Dictionary(Of Long, FolderEntry)
    ''' <summary>By record number: a hash of the name of a file that exists now.</summary>
    Private _live As Integer()
    Private _liveSequence As UShort()
    ''' <summary>"parent|xxxxxx.ext" of the Recycle Bin -> the original path and the time of deletion.</summary>
    Private ReadOnly _bin As New Dictionary(Of String, (Path As String, Time As Date?))(StringComparer.OrdinalIgnoreCase)
    Private _journal As List(Of NtfsData)
    ''' <summary>Names that did not fit into the entry itself and lie in an extension record, by the number of the entry.</summary>
    Private ReadOnly _names As New Dictionary(Of Long, NtfsRecord)
    Private ReadOnly _found As New List(Of FoundFile)

    Private Structure FolderEntry
        Public Name As String
        Public Parent As Long
        Public ParentSequence, Sequence As Integer
        Public InUse As Boolean
    End Structure

    Public ReadOnly Property RecordSize As Integer
        Get
            Return _recordSize
        End Get
    End Property
    Public ReadOnly Property Map As ClusterMap
        Get
            Return _map
        End Get
    End Property

    Public Shared Function TryOpen(source As BlockSource) As NtfsVolume
        Try
            Dim v = Open(source, source.Read(0, 512))
            If v IsNot Nothing Then Return v
            ' the copy of the first sector at the very end, when the first one is damaged
            Return Open(source, source.Read(source.Length - 512, 512))
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is ArgumentException
            Return Nothing
        End Try
    End Function

    Private Shared Function Open(source As BlockSource, boot As Byte()) As NtfsVolume
        If boot.Length < 512 OrElse Not Has(boot, 3, "NTFS    ") Then Return Nothing
        Dim sector = U16(boot, 11), per = CInt(boot(13))
        If per > 128 Then per = 1 << (256 - per)
        If sector < 256 OrElse sector > 8192 OrElse per = 0 Then Return Nothing
        Dim v As New NtfsVolume With {.Source = source, .ClusterSize = sector * per, .Title = "NTFS"}
        If v.ClusterSize > 2097152 Then Return Nothing
        Dim size = CInt(boot(64))
        v._recordSize = If(size > 127, 1 << (256 - size), size * v.ClusterSize)
        If v._recordSize < 512 OrElse v._recordSize > 65536 Then Return Nothing
        For Each lcn In {I64(boot, 48), I64(boot, 56)}
            If lcn <= 0 OrElse lcn > source.Length \ v.ClusterSize Then Continue For
            If v.OpenMft(lcn * v.ClusterSize) Then Return v
        Next
        Return Nothing
    End Function

    Private Function OpenMft(at As Long) As Boolean
        Dim r = NtfsRecord.Parse(Source.Read(at, _recordSize), 0, _recordSize, ClusterSize)
        Dim first = r?.Data.FirstOrDefault(Function(d) d.Name = "" AndAlso d.Runs IsNot Nothing AndAlso d.FirstVcn = 0)
        If first Is Nothing OrElse first.Runs.Count = 0 Then Return False
        Dim parts = first.Runs.ToList(), size = first.Size
        ' a list of files in many pieces continues in extension records, which lie in the part that is already known
        If r.HasList Then
            Dim known = -1L
            While parts.Sum(Function(p) p.Length) < size AndAlso parts.Sum(Function(p) p.Length) <> known
                known = parts.Sum(Function(p) p.Length)
                Dim view As New JoinedSource(Source, parts), pieces As New List(Of NtfsData)
                For n = 1 To Math.Min(known \ _recordSize, 4096) - 1
                    Dim x = NtfsRecord.Parse(view.Read(n * _recordSize, _recordSize), 0, _recordSize, ClusterSize)
                    If x IsNot Nothing AndAlso x.InUse AndAlso x.BaseNumber = 0 AndAlso x.BaseSequence = r.Sequence AndAlso n >= 11 Then pieces.AddRange(x.Data.Where(Function(d) d.Name = "" AndAlso d.Runs IsNot Nothing AndAlso d.FirstVcn > 0))
                Next
                parts = first.Runs.ToList()
                For Each piece In pieces.OrderBy(Function(d) d.FirstVcn)
                    If piece.FirstVcn * ClusterSize = parts.Sum(Function(p) p.Length) Then parts.AddRange(piece.Runs)
                Next
            End While
        End If
        _mftParts = parts.ToArray()
        _mft = New JoinedSource(Source, parts)
        ReadMap()
        Return True
    End Function

    Private Sub ReadMap()
        Dim r = NtfsRecord.Parse(_mft.Read(6L * _recordSize, _recordSize), 0, _recordSize, ClusterSize)
        Dim d = r?.Data.FirstOrDefault(Function(x) x.Name = "")
        If d Is Nothing Then Return
        Dim size = CInt(Math.Min(d.Size, Source.Length \ ClusterSize \ 8 + 8))
        Dim bits = If(d.Resident, New JoinedSource(Source, d.Runs).Read(0, size))
        _map = New ClusterMap(bits, Source.Length \ ClusterSize)
    End Sub

    Public Overrides Function FreeSpace() As List(Of Extent)
        Return _map?.Free(ClusterSize)
    End Function

    Private Shared Function Hash(name As String) As Integer
        Dim h = -2128831035
        For Each c In name
            h = CInt((CLng(h Xor AscW(Char.ToUpperInvariant(c))) * 16777619L) And &H7FFFFFFFL)
        Next
        Return If(h = 0, 1, h)
    End Function

    ''' <summary>Is this very entry a file that exists now?</summary>
    Public Function IsLive(number As Long, sequence As Integer) As Boolean
        Return _live IsNot Nothing AndAlso number >= 0 AndAlso number < _live.Length AndAlso _live(CInt(number)) <> 0 AndAlso _liveSequence(CInt(number)) = sequence
    End Function

    Public Overrides Function FindDeleted(report As Action(Of Double), found As Action(Of FoundFile), cancel As CancellationToken) As Boolean
        Return Load(report, found, Function(r) Not r.InUse, cancel)
    End Function

    ''' <summary>In a snapshot: the files that existed then and are gone in the drive of today.</summary>
    Public Function FindMissing(today As NtfsVolume, report As Action(Of Double), found As Action(Of FoundFile), cancel As CancellationToken) As Boolean
        Return Load(report, Sub(f)
                                f.Method = Method.Snapshot
                                f.State = State.Excellent
                                f.Reused = 0
                                found(f)
                            End Sub, Function(r) r.InUse AndAlso r.Number >= 24 AndAlso Not today.IsLive(r.Number, r.Sequence), cancel)
    End Function

    Private Function Load(report As Action(Of Double), found As Action(Of FoundFile), wanted As Func(Of NtfsRecord, Boolean), cancel As CancellationToken) As Boolean
        Dim total = _mft.Length \ _recordSize, chunk = Math.Max(1, 4194304 \ _recordSize)
        ReDim _live(CInt(Math.Min(total, 400000000L)) - 1)
        ReDim _liveSequence(_live.Length - 1)
        Dim collect As New Collector(Me), journalParts As New List(Of (Base As Long, Part As NtfsData)), journalNumber = -1L
        Dim buffer(chunk * _recordSize - 1) As Byte
        For first = 0L To total - 1 Step chunk
            If cancel.IsCancellationRequested Then Exit For
            Dim got = _mft.ReadAt(first * _recordSize, buffer, 0, buffer.Length) \ _recordSize
            For i = 0 To got - 1
                Dim r = NtfsRecord.Parse(buffer, i * _recordSize, _recordSize, ClusterSize)
                If r Is Nothing Then Continue For
                r.Number = first + i
                If r.InUse Then
                    If r.BaseNumber = 0 Then
                        If r.Name <> "" OrElse _live(CInt(r.Number)) = 0 Then _live(CInt(r.Number)) = Hash(r.Name)
                        _liveSequence(CInt(r.Number)) = CUShort(r.Sequence)
                        If r.Name = "$UsnJrnl" Then journalNumber = r.Number
                    End If
                    For Each d In r.Data
                        If d.Name = "$J" Then journalParts.Add((If(r.BaseNumber = 0, r.Number, r.BaseNumber), d))
                    Next
                End If
                If r.BaseNumber <> 0 AndAlso r.Name <> "" Then
                    _names(r.BaseNumber) = r
                    If r.InUse AndAlso r.BaseNumber < _live.Length Then _live(CInt(r.BaseNumber)) = Hash(r.Name)
                End If
                If r.IsFolder AndAlso r.BaseNumber = 0 Then _folders(r.Number) = New FolderEntry With {.Name = r.Name, .Parent = r.Parent, .ParentSequence = r.ParentSequence, .Sequence = r.Sequence, .InUse = r.InUse}
                If r.Name.StartsWith("$I", StringComparison.Ordinal) Then NoteBin(r)
                If wanted(r) Then collect.Add(r)
            Next
            report(first / total)
        Next
        _journal = journalParts.Where(Function(p) p.Base = journalNumber).Select(Function(p) p.Part).OrderBy(Function(p) p.FirstVcn).ToList()
        NameFolders(_folders)
        For Each f In collect.Finish(Method.FileTable, _folders, True)
            _found.Add(f)
            found(f)
        Next
        report(1)
        Return Not cancel.IsCancellationRequested
    End Function

    Private Sub NameFolders(folders As Dictionary(Of Long, FolderEntry))
        For Each p In folders.Where(Function(x) x.Value.Name = "").ToList()
            Dim n As NtfsRecord = Nothing
            If _names.TryGetValue(p.Key, n) Then
                folders(p.Key) = New FolderEntry With {.Name = n.Name, .Parent = n.Parent, .ParentSequence = n.ParentSequence, .Sequence = p.Value.Sequence, .InUse = p.Value.InUse}
            Else
                folders.Remove(p.Key)
            End If
        Next
    End Sub

    ''' <summary>
    ''' The Recycle Bin renames "photo.jpg" to "$RX1Y2Z3.jpg" and writes the real path into "$IX1Y2Z3.jpg", a tiny file that
    ''' lives inside the file table. After the bin is emptied both entries are usually still there.
    ''' </summary>
    Private Sub NoteBin(r As NtfsRecord)
        Dim b = r.Data.FirstOrDefault(Function(d) d.Name = "")?.Resident
        If b Is Nothing OrElse b.Length < 28 Then Return
        Dim version = I64(b, 0), path_ = ""
        If version = 1 Then
            path_ = Text.Encoding.Unicode.GetString(b, 24, Math.Min(520, b.Length - 24) And Not 1)
        ElseIf version = 2 Then
            Dim chars = U32(b, 24)
            If chars > 0 AndAlso 28 + chars * 2 <= b.Length Then path_ = Text.Encoding.Unicode.GetString(b, 28, CInt(chars) * 2)
        End If
        Dim zero = path_.IndexOf(ControlChars.NullChar)
        If zero >= 0 Then path_ = path_.Substring(0, zero)
        If path_.Length < 4 OrElse path_(1) <> ":"c Then Return
        _bin(r.Parent & "|" & r.Name.Substring(2)) = (path_.Substring(3), FileTime(I64(b, 16)))
    End Sub

    ''' <summary>The original path of a "$R..." entry, or "".</summary>
    Private Function FromBin(parent As Long, name As String, ByRef time As Date?) As String
        Dim hit As (Path As String, Time As Date?) = Nothing
        If Not name.StartsWith("$R", StringComparison.Ordinal) OrElse Not _bin.TryGetValue(parent & "|" & name.Substring(2), hit) Then Return ""
        time = hit.Time
        Return hit.Path
    End Function

    Private Function PathOf(number As Long, sequence As Integer, folders As Dictionary(Of Long, FolderEntry), ByRef deleted As Date?) As String
        Dim parts As New List(Of String), depth = 0
        While number <> 5 AndAlso depth < 64
            Dim f As FolderEntry = Nothing
            If Not folders.TryGetValue(number, f) Then
                parts.Add("?")
                Exit While
            End If
            ' deleting a folder raises its sequence by one; anything else means that the entry now belongs to another one
            If sequence <> 0 AndAlso f.Sequence <> sequence AndAlso Not (Not f.InUse AndAlso f.Sequence = sequence + 1) Then
                parts.Add("?")
                Exit While
            End If
            Dim original = FromBin(f.Parent, f.Name, deleted)
            If original <> "" Then
                parts.Add(original)
                Exit While
            End If
            parts.Add(f.Name)
            number = f.Parent
            sequence = f.ParentSequence
            depth += 1
        End While
        parts.Reverse()
        Return String.Join("\", parts)
    End Function

    ''' <summary>Puts records together with their extension records and makes files of them.</summary>
    Private Class Collector
        Private ReadOnly _volume As NtfsVolume
        Private ReadOnly _bases As New List(Of NtfsRecord)
        Private ReadOnly _parts As New Dictionary(Of Long, List(Of NtfsRecord))
        Public Sub New(volume As NtfsVolume)
            _volume = volume
        End Sub
        Public Sub Add(r As NtfsRecord)
            If r.BaseNumber <> 0 Then
                Dim list As List(Of NtfsRecord) = Nothing
                If Not _parts.TryGetValue(r.BaseNumber, list) Then
                    list = New List(Of NtfsRecord)
                    _parts(r.BaseNumber) = list
                End If
                If r.Data.Count > 0 Then list.Add(r)
            ElseIf Not r.IsFolder AndAlso (r.Name <> "" OrElse r.HasList) Then
                _bases.Add(r)
            End If
        End Sub

        Public Iterator Function Finish(method_ As Method, folders As Dictionary(Of Long, FolderEntry), useMap As Boolean) As IEnumerable(Of FoundFile)
            For Each r In _bases
                If r.Name = "" Then
                    Dim n As NtfsRecord = Nothing
                    If Not _volume._names.TryGetValue(r.Number, n) Then Continue For
                    r.Name = n.Name
                    r.Parent = n.Parent
                    r.ParentSequence = n.ParentSequence
                    r.NameSize = n.NameSize
                End If
                Dim data = r.Data.AsEnumerable(), extra As List(Of NtfsRecord) = Nothing
                If r.HasList AndAlso _parts.TryGetValue(r.Number, extra) Then
                    ' the sequence of the entry went up by one when the file was deleted
                    data = data.Concat(extra.Where(Function(x) x.BaseSequence = r.Sequence OrElse x.BaseSequence + 1 = r.Sequence).SelectMany(Function(x) x.Data))
                End If
                Dim all = data.ToList()
                If all.Any(Function(d) d.Name = "WofCompressedData") Then Continue For
                Dim deleted As Date? = Nothing, original = _volume.FromBin(r.Parent, r.Name, deleted)
                Dim folder_ = "", name_ = r.Name
                If original <> "" Then
                    name_ = Path_.LeafOf(original)
                    folder_ = Path_.FolderOf(original)
                Else
                    folder_ = _volume.PathOf(r.Parent, r.ParentSequence, folders, deleted)
                End If
                Dim any = False
                For Each stream_ In all.GroupBy(Function(d) d.Name)
                    If stream_.Key = "Zone.Identifier" OrElse stream_.Key.StartsWith("$") Then Continue For
                    Dim f = Build(r, stream_.OrderBy(Function(d) d.FirstVcn).ToList(), useMap)
                    If f Is Nothing Then Continue For
                    f.Method = method_
                    f.Name = If(stream_.Key = "", name_, name_ & ";" & stream_.Key)
                    f.Folder = folder_
                    f.DeletedAt = deleted
                    If stream_.Key = "" Then any = True
                    Yield f
                Next
                ' only the name is left
                If Not any AndAlso r.NameSize > 0 Then
                    Yield New FoundFile With {.Name = name_, .Folder = folder_, .Size = r.NameSize, .Method = method_, .State = State.Lost, .Created = r.Created, .Modified = r.Modified, .DeletedAt = deleted,
                                              .Source = _volume.Source, .RecordNumber = r.Number, .Sequence = r.Sequence, .Reused = 1, .Resident = Array.Empty(Of Byte)()}
                End If
            Next
        End Function

        Private Function Build(r As NtfsRecord, parts As List(Of NtfsData), useMap As Boolean) As FoundFile
            Dim first = parts(0)
            If first.FirstVcn <> 0 OrElse first.Size <= 0 OrElse first.Size > (1L << 50) Then Return Nothing
            Dim f As New FoundFile With {.Size = first.Size, .Created = r.Created, .Modified = r.Modified, .Source = _volume.Source, .RecordNumber = r.Number, .Sequence = r.Sequence,
                                         .ClusterSize = _volume.ClusterSize, .Encrypted = (first.Flags And &H4000) <> 0}
            If first.Resident IsNot Nothing Then
                f.Resident = first.Resident
                f.State = State.Excellent
                Return f
            End If
            Dim runs As New List(Of Extent), at = 0L
            For Each p In parts
                If p.Runs Is Nothing Then Continue For
                Dim start = p.FirstVcn * _volume.ClusterSize
                If start < at Then Continue For
                If start > at Then runs.Add(New Extent(-1, start - at))      ' a missing piece keeps its place
                runs.AddRange(p.Runs)
                at = start + p.Runs.Sum(Function(x) x.Length)
            Next
            f.Extents = runs.ToArray()
            f.Written = first.Written
            If (first.Flags And &HFF) <> 0 AndAlso first.UnitShift > 0 AndAlso first.UnitShift < 12 Then f.CompressionUnit = _volume.ClusterSize << first.UnitShift
            Dim stored = runs.Where(Function(x) Not x.IsHole).Sum(Function(x) x.Length)
            If stored = 0 AndAlso (first.Flags And &H8000) = 0 Then
                If first.Written > 0 Then f.State = State.Lost
                If first.Written > 0 Then f.Reused = 1
                Return f
            End If
            If runs.Any(Function(x) Not x.IsHole AndAlso x.Offset + x.Length > _volume.Source.Length + _volume.ClusterSize) Then
                f.State = State.Lost
                f.Reused = 1
            ElseIf useMap AndAlso _volume._map IsNot Nothing AndAlso stored > 0 Then
                Dim used = runs.Where(Function(x) Not x.IsHole).Sum(Function(x) _volume._map.UsedIn(x.Offset \ _volume.ClusterSize, x.Length \ _volume.ClusterSize))
                f.Reused = used * _volume.ClusterSize / stored
                f.State = If(used = 0, State.Good, If(f.Reused >= 0.999, State.Lost, State.Partial_))
            End If
            Return f
        End Function
    End Class

    ' ---------- old entries outside the file table ----------

    Private _old As List(Of NtfsRecord)

    ''' <summary>True for places that belong to the file table of today.</summary>
    Public Function IsInTable(offset As Long) As Boolean
        For Each p In _mftParts
            If offset >= p.Offset AndAlso offset < p.Offset + p.Length Then Return True
        Next
        Return False
    End Function

    ''' <summary>An entry met while reading the disk. Kept until the end, because the folders may come later.</summary>
    Public Sub AddOld(r As NtfsRecord)
        If _old Is Nothing Then _old = New List(Of NtfsRecord)
        If r.Number < 0 Then Return
        If r.BaseNumber <> 0 AndAlso r.Name <> "" AndAlso Not _names.ContainsKey(r.BaseNumber) Then _names(r.BaseNumber) = r
        If r.BaseNumber = 0 AndAlso ((r.Name = "" AndAlso Not r.HasList) OrElse (r.Number < 24 AndAlso r.Name.StartsWith("$"))) Then Return
        ' the same file as today, only an older copy of its entry
        If r.Number < _live.Length AndAlso _live(CInt(r.Number)) <> 0 AndAlso _live(CInt(r.Number)) = Hash(r.Name) Then Return
        _old.Add(r)
    End Sub

    Public Iterator Function FinishOld() As IEnumerable(Of FoundFile)
        If _old Is Nothing Then Return
        Dim folders As New Dictionary(Of Long, FolderEntry), collect As New Collector(Me)
        For Each r In _old
            If r.IsFolder AndAlso r.BaseNumber = 0 Then folders(r.Number) = New FolderEntry With {.Name = r.Name, .Parent = r.Parent, .ParentSequence = r.ParentSequence, .Sequence = r.Sequence, .InUse = r.InUse}
            If r.Name.StartsWith("$I", StringComparison.Ordinal) Then NoteBin(r)
        Next
        NameFolders(folders)
        For Each p In _folders
            If Not folders.ContainsKey(p.Key) Then folders(p.Key) = p.Value
        Next
        Dim known As New HashSet(Of String)(_found.Select(AddressOf KeyOf))
        For Each r In _old
            collect.Add(r)
        Next
        For Each f In collect.Finish(Method.LostRecord, folders, True)
            If known.Add(KeyOf(f)) Then Yield f
        Next
    End Function

    Private Shared Function KeyOf(f As FoundFile) As String
        Return f.Name.ToUpperInvariant() & "|" & f.Size & "|" & If(f.Extents.Length > 0, f.Extents(0).Offset, -2)
    End Function

    ' ---------- the change journal ----------

    ''' <summary>
    ''' Reads the change journal: which files were deleted and when. Fills in the time of deletion, and the first name of
    ''' files that went through the Recycle Bin.
    ''' </summary>
    Public Function ReadJournal(report As Action(Of Double), cancel As CancellationToken) As List(Of Deletion)
        Dim out As New List(Of Deletion)
        If _journal Is Nothing OrElse _journal.Count = 0 Then Return out
        Dim parts = _journal.Where(Function(d) d.Runs IsNot Nothing).SelectMany(Function(d) d.Runs).Where(Function(e) Not e.IsHole).ToList()
        Dim view As New JoinedSource(Source, parts), renamed As New Dictionary(Of (Long, Integer), (Name As String, Parent As Long, ParentSequence As Integer))
        Dim buffer(1048575) As Byte
        For at = 0L To view.Length - 1 Step buffer.Length
            If cancel.IsCancellationRequested Then Exit For
            Dim n = view.ReadAt(at, buffer, 0, buffer.Length), p = 0
            While p + 60 <= n
                Dim length = U32(buffer, p), major = U16(buffer, p + 4), wide = If(major = 3, 16, 0)
                If length < 60 OrElse length > 1024 OrElse (length And 7) <> 0 OrElse (major <> 2 AndAlso major <> 3) OrElse p + length > n Then
                    ' records never cross a page: go on with the next one
                    p = (p \ 4096 + 1) * 4096
                    Continue While
                End If
                Dim number = I64(buffer, p + 8) And &HFFFFFFFFFFFFL, sequence = U16(buffer, p + 14)
                Dim q = p + 16 + wide \ 2, parent = I64(buffer, q) And &HFFFFFFFFFFFFL, parentSequence = U16(buffer, q + 6)
                Dim time = FileTime(I64(buffer, p + 32 + wide)), reason = U32(buffer, p + 40 + wide)
                Dim chars = U16(buffer, p + 56 + wide), from = U16(buffer, p + 58 + wide)
                If chars > 0 AndAlso from + chars <= length AndAlso time.HasValue Then
                    Dim name_ = Text.Encoding.Unicode.GetString(buffer, p + from, chars), key = (number, sequence)
                    If (reason And &H1000) <> 0 AndAlso Not name_.StartsWith("$R", StringComparison.Ordinal) Then renamed(key) = (name_, parent, parentSequence)
                    If (reason And &H200) <> 0 AndAlso (reason And &H80000000L) <> 0 Then
                        Dim old As (Name As String, Parent As Long, ParentSequence As Integer) = Nothing, when_ As Date? = Nothing
                        Dim d As New Deletion With {.Time = time.Value, .Name = name_, .RecordNumber = number, .Sequence = sequence}
                        Dim original = FromBin(parent, name_, when_)
                        If original <> "" Then
                            d.Name = Path_.LeafOf(original)
                            d.Folder = Path_.FolderOf(original)
                        Else
                            If name_.StartsWith("$R", StringComparison.Ordinal) AndAlso renamed.TryGetValue(key, old) Then
                                d.Name = old.Name
                                parent = old.Parent
                                parentSequence = old.ParentSequence
                            End If
                            d.Folder = PathOf(parent, parentSequence, _folders, when_)
                        End If
                        out.Add(d)
                    End If
                End If
                p += CInt(length)
            End While
            report(at / view.Length)
        Next
        Dim latest As New Dictionary(Of (Long, Integer), Deletion)
        For Each d In out
            latest((d.RecordNumber, d.Sequence)) = d
        Next
        For Each f In _found
            Dim d As Deletion = Nothing
            If Not latest.TryGetValue((f.RecordNumber, f.Sequence - 1), d) AndAlso Not latest.TryGetValue((f.RecordNumber, f.Sequence), d) Then Continue For
            d.File = f
            If f.DeletedAt Is Nothing Then f.DeletedAt = d.Time
            If f.Name.StartsWith("$R", StringComparison.Ordinal) AndAlso Not d.Name.StartsWith("$R", StringComparison.Ordinal) Then
                f.Name = d.Name
                f.Folder = d.Folder
            End If
        Next
        out.Reverse()
        Return out
    End Function
End Class

''' <summary>Windows paths, also when the tests run on Linux.</summary>
Public Module Path_
    Public Function LeafOf(p As String) As String
        Return p.Substring(p.LastIndexOf("\"c) + 1)
    End Function
    Public Function FolderOf(p As String) As String
        Dim i = p.LastIndexOf("\"c)
        Return If(i < 0, "", p.Substring(0, i))
    End Function
End Module
