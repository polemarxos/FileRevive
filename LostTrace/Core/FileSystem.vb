Imports System.Collections.Generic
Imports System.Threading

''' <summary>What a file system can tell about its deleted files.</summary>
Public MustInherit Class FileSystem
    Public Property Source As BlockSource
    Public Property Title As String = ""
    Public Property ClusterSize As Integer = 4096
    ''' <summary>Looks through the lists of files. report gets 0 to 1.</summary>
    Public MustOverride Function FindDeleted(report As Action(Of Double), found As Action(Of FoundFile), cancel As CancellationToken) As Boolean
    ''' <summary>The places no file uses now, in order; Nothing when it is not known.</summary>
    Public MustOverride Function FreeSpace() As List(Of Extent)

    ''' <summary>The file system on a source, or Nothing.</summary>
    Public Shared Function Detect(source As BlockSource) As FileSystem
        Return If(DirectCast(NtfsVolume.TryOpen(source), FileSystem), FatVolume.TryOpen(source))
    End Function

    ''' <summary>BitLocker: only the open drive (C:) can be read, not the disk under it.</summary>
    Public Shared Function IsBitLocker(source As BlockSource) As Boolean
        Return Has(source.Read(0, 512), 3, "-FVE-FS-")
    End Function
End Class

''' <summary>One bit for each cluster: in use or free.</summary>
Public Class ClusterMap
    Private ReadOnly _bits As Byte()
    Public ReadOnly Property Count As Long
    Public Sub New(bits As Byte(), count_ As Long)
        _bits = bits
        Count = Math.Min(count_, CLng(bits.Length) * 8)
    End Sub
    Public Function InUse(cluster As Long) As Boolean
        If cluster < 0 OrElse cluster >= Count Then Return False
        Return (_bits(CInt(cluster >> 3)) And (1 << CInt(cluster And 7))) <> 0
    End Function
    Public Function UsedIn(first As Long, n As Long) As Long
        Dim used = 0L
        For c = first To first + n - 1
            If (c And 7) = 0 AndAlso c + 8 <= first + n AndAlso c + 8 <= Count Then
                Dim b = _bits(CInt(c >> 3))
                If b = 0 OrElse b = 255 Then
                    If b = 255 Then used += 8
                    c += 7
                    Continue For
                End If
            End If
            If InUse(c) Then used += 1
        Next
        Return used
    End Function
    ''' <summary>Runs of free clusters; firstByte is where cluster 0 starts.</summary>
    Public Function Free(clusterSize As Integer, Optional firstByte As Long = 0) As List(Of Extent)
        Dim out As New List(Of Extent), start = -1L, c = 0L
        While c < Count
            If (c And 7) = 0 AndAlso c + 8 <= Count Then
                Dim b = _bits(CInt(c >> 3))
                If (b = 255 AndAlso start < 0) OrElse (b = 0 AndAlso start >= 0) Then
                    c += 8
                    Continue While
                End If
            End If
            If InUse(c) Then
                If start >= 0 Then out.Add(New Extent(firstByte + start * clusterSize, (c - start) * clusterSize))
                start = -1
            ElseIf start < 0 Then
                start = c
            End If
            c += 1
        End While
        If start >= 0 Then out.Add(New Extent(firstByte + start * clusterSize, (Count - start) * clusterSize))
        Return out
    End Function
End Class
