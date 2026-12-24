Imports System.Collections.Generic
Imports System.IO
Imports System.Linq
Imports System.Threading

''' <summary>FAT12, FAT16, FAT32 and exFAT: USB sticks and memory cards.</summary>
Public Class FatVolume
    Inherits FileSystem

    Private _bits As Integer          ' 12, 16, 32 or 64 (exFAT)
    Private _fat As Byte()
    Private _dataStart, _clusters, _rootCluster, _rootStart, _rootLength As Long
    Private _map As ClusterMap
    Private _seen As HashSet(Of Long)
    Private _done As Long
    Private _found As Action(Of FoundFile)
    Private _cancel As CancellationToken
    Private _report As Action(Of Double)

    Public Shared Function TryOpen(source As BlockSource) As FatVolume
        Try
            Dim b = source.Read(0, 512)
            Return If(OpenFat(source, b), OpenExFat(source, b))
        Catch ex As IOException
            Return Nothing
        End Try
    End Function

    Private Shared Function OpenFat(source As BlockSource, b As Byte()) As FatVolume
        If b.Length < 512 OrElse b(510) <> &H55 OrElse b(511) <> &HAA OrElse (b(0) <> &HEB AndAlso b(0) <> &HE9) Then Return Nothing
        Dim sector = U16(b, 11), per = CInt(b(13)), reserved = U16(b, 14), copies = CInt(b(16)), rootEntries = U16(b, 17)
        If (sector <> 512 AndAlso sector <> 1024 AndAlso sector <> 2048 AndAlso sector <> 4096) OrElse per = 0 OrElse (per And (per - 1)) <> 0 OrElse reserved = 0 OrElse copies = 0 OrElse copies > 4 Then Return Nothing
        Dim total = If(U16(b, 19) <> 0, CLng(U16(b, 19)), U32(b, 32)), fatSectors = If(U16(b, 22) <> 0, CLng(U16(b, 22)), U32(b, 36))
        If total = 0 OrElse fatSectors = 0 Then Return Nothing
        Dim rootSectors = (rootEntries * 32 + sector - 1) \ sector, first = reserved + copies * fatSectors + rootSectors
        If total <= first Then Return Nothing
        Dim v As New FatVolume With {.Source = source, .ClusterSize = sector * per, ._clusters = (total - first) \ per, ._dataStart = first * sector}
        v._bits = If(v._clusters < 4085, 12, If(v._clusters < 65525, 16, 32))
        If rootEntries = 0 Then v._bits = 32
        v.Title = "FAT" & v._bits
        v._rootStart = (reserved + copies * fatSectors) * sector
        v._rootLength = rootSectors * CLng(sector)
        If v._bits = 32 Then v._rootCluster = U32(b, 44)
        v._fat = source.Read(reserved * CLng(sector), CInt(Math.Min(fatSectors * sector, 1L << 30)))
        If v._fat.Length < 16 OrElse v._fat(0) < &HF0 Then Return Nothing
        Dim bits(CInt((v._clusters + 7) \ 8) - 1) As Byte
        For c = 0L To v._clusters - 1
            If v.NextOf(c + 2) <> 0 Then bits(CInt(c >> 3)) = CByte(bits(CInt(c >> 3)) Or (1 << CInt(c And 7)))
        Next
        v._map = New ClusterMap(bits, v._clusters)
        Return v
    End Function

    Private Shared Function OpenExFat(source As BlockSource, b As Byte()) As FatVolume
        If b.Length < 512 OrElse Not Has(b, 3, "EXFAT   ") Then Return Nothing
        Dim ss = CInt(b(108)), cs = CInt(b(109))
        If ss < 9 OrElse ss > 12 OrElse cs > 25 - ss Then Return Nothing
        Dim v As New FatVolume With {.Source = source, .ClusterSize = 1 << (ss + cs), ._bits = 64, .Title = "exFAT", ._clusters = U32(b, 92), ._dataStart = U32(b, 88) << ss, ._rootCluster = U32(b, 96)}
        v._fat = source.Read(U32(b, 80) << ss, CInt(Math.Min(U32(b, 84) << ss, 1L << 30)))
        If v._fat.Length < 16 Then Return Nothing
        ' the map of used clusters is a file that the root folder points to
        Dim root = v.ReadChain(v._rootCluster, 1L << 24, False)
        For i = 0 To root.Length - 32 Step 32
            If root(i) = 0 Then Exit For
            If root(i) = &H81 AndAlso (root(i + 1) And 1) = 0 Then
                Dim size = I64(root, i + 24)
                If size > 0 AndAlso size < (1L << 30) Then v._map = New ClusterMap(v.ReadChain(U32(root, i + 20), size, False), v._clusters)
                Exit For
            End If
        Next
        Return If(root.Length = 0, Nothing, v)
    End Function

    Private Function NextOf(cluster As Long) As Long
        Select Case _bits
            Case 12
                Dim v = U16(_fat, CInt(cluster + cluster \ 2))
                Return If((cluster And 1) = 1, v >> 4, v And &HFFF)
            Case 16 : Return U16(_fat, CInt(cluster * 2))
            Case 32 : Return U32(_fat, CInt(cluster * 4)) And &HFFFFFFFL
            Case Else : Return U32(_fat, CInt(cluster * 4))
        End Select
    End Function

    Private Function IsCluster(c As Long) As Boolean
        Return c >= 2 AndAlso c < _clusters + 2
    End Function

    Private Function PlaceOf(cluster As Long) As Long
        Return _dataStart + (cluster - 2) * ClusterSize
    End Function

    Private Function Chain(first As Long, size As Long) As List(Of Extent)
        Dim out As New List(Of Extent), c = first, left_ = (size + ClusterSize - 1) \ ClusterSize
        While IsCluster(c) AndAlso left_ > 0
            Dim last = out.Count - 1
            If last >= 0 AndAlso out(last).Offset + out(last).Length = PlaceOf(c) Then
                out(last) = New Extent(out(last).Offset, out(last).Length + ClusterSize)
            Else
                out.Add(New Extent(PlaceOf(c), ClusterSize))
            End If
            left_ -= 1
            c = NextOf(c)
        End While
        Return out
    End Function

    Private Function ReadChain(first As Long, limit As Long, contiguous As Boolean) As Byte()
        If Not IsCluster(first) Then Return Array.Empty(Of Byte)()
        If contiguous Then Return Source.Read(PlaceOf(first), CInt(Math.Min(limit, 1L << 28)))
        Dim view As New JoinedSource(Source, Chain(first, limit))
        Return view.Read(0, CInt(Math.Min(view.Length, limit)))
    End Function

    Public Overrides Function FreeSpace() As List(Of Extent)
        If _map Is Nothing Then Return Nothing
        Return _map.Free(ClusterSize, _dataStart)
    End Function

    Public Overrides Function FindDeleted(report As Action(Of Double), found As Action(Of FoundFile), cancel As CancellationToken) As Boolean
        _seen = New HashSet(Of Long)
        _found = found
        _cancel = cancel
        _report = report
        _done = 0
        If _bits = 64 Then
            ScanExFat(ReadChain(_rootCluster, 1L << 26, False), "", 0, False)
        ElseIf _bits = 32 Then
            ScanFat(ReadChain(_rootCluster, 1L << 26, False), "", 0, False, _rootCluster)
        Else
            ScanFat(Source.Read(_rootStart, CInt(_rootLength)), "", 0, False, 0)
        End If
        report(1)
        Return Not cancel.IsCancellationRequested
    End Function

    Private Sub Step_()
        _done += 1
        ' the number of folders is not known before: come closer and closer to the end
        If _done Mod 16 = 0 Then _report(1 - 1 / (1 + _done / 400))
    End Sub

    Private Shared Function DosTime(d As Integer, t As Integer) As Date?
        Dim year_ = 1980 + (d >> 9), month_ = (d >> 5) And 15, day_ = d And 31
        If month_ < 1 OrElse month_ > 12 OrElse day_ < 1 OrElse day_ > Date.DaysInMonth(year_, month_) OrElse (t >> 11) > 23 OrElse ((t >> 5) And 63) > 59 OrElse (t And 31) > 29 Then Return Nothing
        Return New Date(year_, month_, day_, t >> 11, (t >> 5) And 63, (t And 31) * 2, DateTimeKind.Local).ToUniversalTime()
    End Function

    ''' <summary>Where a deleted file most likely lies: from its first cluster on, stepping over clusters that others use.</summary>
    Private Sub Guess(f As FoundFile, first As Long, strict As Boolean)
        f.ClusterSize = ClusterSize
        f.Source = Source
        If Not IsCluster(first) Then
            f.State = State.Lost
            f.Reused = 1
            Return
        End If
        Dim need = (f.Size + ClusterSize - 1) \ ClusterSize
        If _map Is Nothing OrElse strict Then
            f.Extents = {New Extent(PlaceOf(first), Math.Min(need, _clusters + 2 - first) * ClusterSize)}
            If _map IsNot Nothing Then f.Reused = _map.UsedIn(first - 2, need) / Math.Max(1, need)
        ElseIf _map.InUse(first - 2) Then
            f.Extents = {New Extent(PlaceOf(first), Math.Min(need, _clusters + 2 - first) * ClusterSize)}
            f.Reused = 1
        Else
            Dim parts As New List(Of Extent), c = first - 2, left_ = need
            While left_ > 0 AndAlso c < _clusters
                If Not _map.InUse(c) Then
                    Dim start = c
                    While c < _clusters AndAlso left_ > 0 AndAlso Not _map.InUse(c)
                        c += 1
                        left_ -= 1
                    End While
                    parts.Add(New Extent(PlaceOf(start + 2), (c - start) * ClusterSize))
                Else
                    c += 1
                End If
            End While
            f.Extents = parts.ToArray()
            If left_ > 0 Then f.Reused = left_ / need
        End If
        f.State = If(f.Reused = 0, State.Good, If(f.Reused >= 0.999, State.Lost, State.Partial_))
    End Sub

    Private Sub ScanFat(b As Byte(), folder As String, depth As Integer, deletedFolder As Boolean, folderCluster As Long)
        Step_()
        Dim longParts As New List(Of (Order As Integer, Text As String, Check As Integer))
        For i = 0 To b.Length - 32 Step 32
            If _cancel.IsCancellationRequested Then Return
            If b(i) = 0 Then
                If deletedFolder Then Return
                Exit For
            End If
            Dim gone = b(i) = &HE5, attributes = b(i + 11)
            If attributes = 15 Then
                Dim piece = Text.Encoding.Unicode.GetString(b, i + 1, 10) & Text.Encoding.Unicode.GetString(b, i + 14, 12) & Text.Encoding.Unicode.GetString(b, i + 28, 4)
                Dim zero = piece.IndexOf(ControlChars.NullChar)
                If zero >= 0 Then piece = piece.Substring(0, zero)
                If longParts.Count > 0 AndAlso longParts(0).Check <> b(i + 13) Then longParts.Clear()
                longParts.Insert(0, (b(i), piece, b(i + 13)))
                Continue For
            End If
            Dim name_ = String.Concat(longParts.Select(Function(p) p.Text))
            longParts.Clear()
            If (attributes And 8) <> 0 OrElse b(i) = AscW("."c) Then Continue For
            Dim bad = (attributes And &HC0) <> 0
            If Not bad Then
                For k = 1 To 10
                    If b(i + k) < 32 Then bad = True
                Next
            End If
            If bad Then
                If deletedFolder Then Return      ' this is not a folder any more
                Continue For
            End If
            If name_ = "" Then
                Dim stem = Text.Encoding.Latin1.GetString(b, i, 8).TrimEnd(), ext = Text.Encoding.Latin1.GetString(b, i + 8, 3).TrimEnd()
                If gone Then stem = "_" & stem.Substring(Math.Min(1, stem.Length))
                name_ = stem & If(ext = "", "", "." & ext)
            End If
            Dim low = CLng(U16(b, i + 26)), high = If(_bits = 32, CLng(U16(b, i + 20)), 0L), first = low Or (high << 16), size = U32(b, i + 28), isFolder = (attributes And 16) <> 0
            Dim path_ = If(folder = "", name_, folder & "\" & name_)
            If isFolder Then
                If depth > 40 OrElse Not IsCluster(first) Then Continue For
                If gone OrElse deletedFolder Then
                    Dim place = first
                    If gone AndAlso high = 0 Then place = FindHigh(low, folderCluster, Function(c) LooksLikeFolder(c))
                    If place > 0 AndAlso LooksLikeFolder(place) AndAlso _seen.Add(place) Then ScanFat(ReadDeletedFolder(place), path_, depth + 1, True, place)
                ElseIf _seen.Add(first) Then
                    ScanFat(ReadChain(first, 1L << 26, False), path_, depth + 1, False, first)
                End If
                Continue For
            End If
            If Not (gone OrElse deletedFolder) OrElse size = 0 Then Continue For
            Dim f As New FoundFile With {.Name = name_, .Folder = folder, .Size = size, .Method = Method.FileTable, .Modified = DosTime(U16(b, i + 24), U16(b, i + 22)), .Created = DosTime(U16(b, i + 16), U16(b, i + 14))}
            ' Windows erases the upper half of the first cluster when it deletes on FAT32: look for the place that fits
            If _bits = 32 AndAlso high = 0 AndAlso _clusters > 65536 Then
                first = FindHigh(low, folderCluster, Function(c) Not _map.InUse(c - 2) AndAlso Signatures.Matches(f.Ext, Source.Read(PlaceOf(c), 4096)) = Match.Yes)
                If first = 0 Then first = low Or (folderCluster And Not &HFFFFL)
            End If
            Guess(f, first, False)
            _found(f)
        Next
    End Sub

    Private Function FindHigh(low As Long, near As Long, good As Func(Of Long, Boolean)) As Long
        Dim best = near >> 16, top = (_clusters + 1) >> 16
        For d = 0L To top
            For Each h In If(d = 0, {best}, {best + d, best - d})
                If h < 0 OrElse h > top Then Continue For
                Dim c = low Or (h << 16)
                If IsCluster(c) AndAlso good(c) Then Return c
            Next
        Next
        Return 0
    End Function

    Private Function LooksLikeFolder(cluster As Long) As Boolean
        If Not IsCluster(cluster) Then Return False
        Dim b = Source.Read(PlaceOf(cluster), 64)
        Return b.Length = 64 AndAlso b(0) = AscW("."c) AndAlso b(1) = 32 AndAlso b(11) = 16 AndAlso b(32) = AscW("."c) AndAlso b(33) = AscW("."c)
    End Function

    ''' <summary>A deleted folder: its chain is gone, so the clusters after the first one, as long as they are free.</summary>
    Private Function ReadDeletedFolder(first As Long) As Byte()
        Dim n = 1L
        While n < 64 AndAlso n * ClusterSize < 1048576 AndAlso IsCluster(first + n) AndAlso Not _map.InUse(first + n - 2)
            n += 1
        End While
        Return Source.Read(PlaceOf(first), CInt(n * ClusterSize))
    End Function

    Private Sub ScanExFat(b As Byte(), folder As String, depth As Integer, deletedFolder As Boolean)
        Step_()
        Dim i = 0
        While i + 32 <= b.Length
            If _cancel.IsCancellationRequested Then Return
            Dim type = b(i)
            If type = 0 Then Return
            If (type And &H7F) <> 5 Then
                i += 32
                Continue While
            End If
            Dim gone = type < 128, n = CInt(b(i + 1)), live As Byte = If(gone, CByte(0), CByte(&H80))
            If n < 2 OrElse n > 18 OrElse i + (n + 1) * 32 > b.Length OrElse b(i + 32) <> (&H40 Or live) Then
                i += 32
                Continue While
            End If
            Dim s = i + 32, chars = CInt(b(s + 3)), name_ = "", ok = True
            For k = 2 To n
                If b(i + k * 32) <> (&H41 Or live) Then
                    ok = k > 2 AndAlso name_.Length >= chars
                    Exit For
                End If
                name_ &= Text.Encoding.Unicode.GetString(b, i + k * 32 + 2, 30)
            Next
            If Not ok OrElse chars = 0 Then
                i += 32
                Continue While
            End If
            name_ = name_.Substring(0, Math.Min(chars, name_.Length))
            Dim attributes = U16(b, i + 4), contiguous = (b(s + 1) And 2) <> 0, first = U32(b, s + 20), size = I64(b, s + 24), written = I64(b, s + 8)
            Dim path_ = If(folder = "", name_, folder & "\" & name_)
            If (attributes And 16) <> 0 Then
                If depth <= 40 AndAlso size > 0 AndAlso size <= (1L << 28) AndAlso IsCluster(first) AndAlso _seen.Add(first) Then
                    Dim usable = Not gone OrElse _map Is Nothing OrElse Not _map.InUse(first - 2)
                    If usable Then ScanExFat(ReadChain(first, size, contiguous OrElse NextOf(first) = 0), path_, depth + 1, deletedFolder OrElse gone)
                End If
            ElseIf (gone OrElse deletedFolder) AndAlso size > 0 AndAlso size <= Source.Length Then
                Dim f As New FoundFile With {.Name = name_, .Folder = folder, .Size = size, .Method = Method.FileTable, .Written = written,
                                             .Created = DosTime(U16(b, i + 10), U16(b, i + 8)), .Modified = DosTime(U16(b, i + 14), U16(b, i + 12))}
                Guess(f, first, contiguous)
                ' the chain usually stays in the table after a deletion
                If Not contiguous AndAlso IsCluster(first) Then
                    Dim parts = Chain(first, size)
                    If parts.Sum(Function(p) p.Length) >= size Then
                        Dim used = If(_map Is Nothing, 0L, parts.Sum(Function(p) _map.UsedIn((p.Offset - _dataStart) \ ClusterSize, p.Length \ ClusterSize)))
                        f.Extents = parts.ToArray()
                        f.Reused = used * ClusterSize / parts.Sum(Function(p) p.Length)
                        f.State = If(used = 0, State.Good, If(f.Reused >= 0.999, State.Lost, State.Partial_))
                    End If
                End If
                _found(f)
            End If
            i += (n + 1) * 32
        End While
    End Sub
End Class
