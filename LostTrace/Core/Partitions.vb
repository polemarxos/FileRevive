Imports System.Collections.Generic
Imports System.Linq

Public Module Partitions
    ''' <summary>The partitions of a whole disk (GPT or MBR), each as a source of its own.</summary>
    Public Function List(disk As BlockSource) As List(Of SliceSource)
        Dim out As New List(Of SliceSource)
        For Each sector In {512, 4096}
            Dim head = disk.Read(sector, 512)
            If Has(head, 0, "EFI PART") Then
                Dim at = I64(head, 72) * sector, n = CInt(Math.Min(U32(head, 80), 256)), size = CInt(U32(head, 84))
                If size >= 128 AndAlso size <= 4096 Then
                    Dim table = disk.Read(at, n * size)
                    For i = 0 To table.Length - size Step size
                        If IsZero(table.AsSpan(i, 16).ToArray()) Then Continue For
                        Dim first = I64(table, i + 32), last = I64(table, i + 40)
                        If last >= first Then Add(out, disk, first * sector, (last - first + 1) * sector)
                    Next
                End If
                If out.Count > 0 Then Return Sorted(out)
            End If
        Next
        Dim mbr = disk.Read(0, 512)
        If mbr.Length = 512 AndAlso mbr(510) = &H55 AndAlso mbr(511) = &HAA Then
            For i = 0 To 3
                Dim p = 446 + i * 16, type = mbr(p + 4), start = U32(mbr, p + 8) * disk.SectorSize, size = U32(mbr, p + 12) * disk.SectorSize
                If type = 0 OrElse type = &HEE OrElse size = 0 Then Continue For
                If type = 5 OrElse type = 15 Then
                    ' logical partitions: a chain of small tables
                    Dim table = start, guard_ = 0
                    While guard_ < 64
                        Dim e = disk.Read(table, 512)
                        If e.Length < 512 OrElse e(510) <> &H55 Then Exit While
                        If e(450) <> 0 Then Add(out, disk, table + U32(e, 454) * disk.SectorSize, U32(e, 458) * disk.SectorSize)
                        If e(466) = 0 Then Exit While
                        table = start + U32(e, 470) * disk.SectorSize
                        guard_ += 1
                    End While
                Else
                    Add(out, disk, start, size)
                End If
            Next
        End If
        Return Sorted(out)
    End Function

    Private Sub Add(out As List(Of SliceSource), disk As BlockSource, start As Long, size As Long)
        If start > 0 AndAlso start < disk.Length Then out.Add(New SliceSource(disk, start, size, ""))
    End Sub

    Private Function Sorted(list_ As List(Of SliceSource)) As List(Of SliceSource)
        Dim s = list_.OrderBy(Function(p) p.Start).ToList()
        For i = 0 To s.Count - 1
            s(i).Name = "#" & (i + 1)
        Next
        Return s
    End Function
End Module
