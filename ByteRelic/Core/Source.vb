Imports System.Collections.Generic
Imports System.IO
Imports System.Linq
Imports System.Threading
Imports Microsoft.Win32.SafeHandles

''' <summary>A piece of a disk: where it starts (bytes) and how long it is. Offset -1 = a hole that reads as zeros.</summary>
Public Structure Extent
    Public Offset As Long
    Public Length As Long
    Public Sub New(offset_ As Long, length_ As Long)
        Offset = offset_
        Length = length_
    End Sub
    Public ReadOnly Property IsHole As Boolean
        Get
            Return Offset < 0
        End Get
    End Property
End Structure

''' <summary>
''' Something that can be read at any place: a drive, a whole disk, a disk copy or a part of one. There is no way to write
''' through it, on purpose: nothing in the app can change the disk that is being examined.
''' </summary>
Public MustInherit Class BlockSource
    Implements IDisposable

    Public Property Name As String = ""
    Public Property SectorSize As Integer = 512
    Public MustOverride ReadOnly Property Length As Long

    ''' <summary>Bytes that the disk could not read; they come back as zeros.</summary>
    Public Overridable ReadOnly Property BadBytes As Long
        Get
            Return 0
        End Get
    End Property

    ''' <summary>Reads up to count bytes; fewer only at the end. Safe to call from several threads.</summary>
    Public MustOverride Function ReadAt(offset As Long, buffer As Byte(), index As Integer, count As Integer) As Integer

    Public Function Read(offset As Long, count As Integer) As Byte()
        If offset < 0 OrElse offset >= Length OrElse count <= 0 Then Return Array.Empty(Of Byte)()
        count = CInt(Math.Min(count, Length - offset))
        Dim b(count - 1) As Byte
        Dim n = ReadAt(offset, b, 0, count)
        If n < count Then Array.Resize(b, Math.Max(0, n))
        Return b
    End Function

    Public Overridable Sub Dispose() Implements IDisposable.Dispose
    End Sub
End Class

''' <summary>
''' A disk that can only be read in whole sectors. Turns any read into such reads, and finds the bad sectors when a large
''' read fails; only those become zeros.
''' </summary>
Public MustInherit Class SectorSource
    Inherits BlockSource
    Private _bad As Long

    ''' <summary>One read of whole sectors; -1 when the disk reports an error.</summary>
    Protected MustOverride Function Raw(offset As Long, buffer As Byte(), count As Integer) As Integer

    Public Overrides ReadOnly Property BadBytes As Long
        Get
            Return _bad
        End Get
    End Property

    ' in VB "a \ b * c" means "a \ (b * c)": the brackets are needed
    Private Function Down(place As Long) As Long
        Return (place \ SectorSize) * SectorSize
    End Function

    Public Overrides Function ReadAt(offset As Long, buffer As Byte(), index As Integer, count As Integer) As Integer
        If offset < 0 OrElse offset >= Length OrElse count <= 0 Then Return 0
        count = CInt(Math.Min(count, Length - offset))
        Dim first = Down(offset), last = Down(offset + count + SectorSize - 1)
        If index = 0 AndAlso first = offset AndAlso last = offset + count Then Return Careful(first, buffer, count)
        Dim whole(CInt(last - first) - 1) As Byte, n = Careful(first, whole, whole.Length), usable = CInt(Math.Max(0, Math.Min(count, n - (offset - first))))
        If usable > 0 Then Array.Copy(whole, CInt(offset - first), buffer, index, usable)
        Return usable
    End Function

    Private Function Careful(offset As Long, buffer As Byte(), count As Integer) As Integer
        Dim n = Raw(offset, buffer, count)
        If n = count Then Return n
        Dim done = CInt(Down(Math.Max(0, n)))
        While done < count
            Dim want = Math.Min(65536, count - done), small(want - 1) As Byte
            If Raw(offset + done, small, want) = want Then
                Array.Copy(small, 0, buffer, done, want)
            Else
                For i = 0 To want - 1 Step SectorSize
                    Dim one(SectorSize - 1) As Byte
                    If Raw(offset + done + i, one, SectorSize) = SectorSize Then
                        Array.Copy(one, 0, buffer, done + i, SectorSize)
                    Else
                        Array.Clear(buffer, done + i, SectorSize)
                        _bad += SectorSize
                    End If
                Next
            End If
            done += want
        End While
        Return count
    End Function
End Class

''' <summary>A disk copy (.img, .dd, .raw, .001) made by this or another program.</summary>
Public Class ImageSource
    Inherits BlockSource
    Private ReadOnly _file As SafeFileHandle
    Private ReadOnly _length As Long
    Public ReadOnly Property FilePath As String

    Public Sub New(path_ As String)
        FilePath = path_
        _file = File.OpenHandle(path_, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)
        _length = RandomAccess.GetLength(_file)
        Name = Path.GetFileName(path_)
    End Sub
    Public Overrides ReadOnly Property Length As Long
        Get
            Return _length
        End Get
    End Property
    Public Overrides Function ReadAt(offset As Long, buffer As Byte(), index As Integer, count As Integer) As Integer
        Dim done = 0
        While done < count
            Dim n = RandomAccess.Read(_file, buffer.AsSpan(index + done, count - done), offset + done)
            If n <= 0 Then Exit While
            done += n
        End While
        Return done
    End Function
    Public Overrides Sub Dispose()
        _file.Dispose()
    End Sub
End Class

''' <summary>A partition inside a disk or a disk copy.</summary>
Public Class SliceSource
    Inherits BlockSource
    Private ReadOnly _whole As BlockSource
    Private ReadOnly _length As Long
    Public ReadOnly Property Start As Long
    Public Sub New(whole As BlockSource, start_ As Long, length_ As Long, name_ As String)
        _whole = whole
        Start = start_
        _length = Math.Max(0, Math.Min(length_, whole.Length - start_))
        SectorSize = whole.SectorSize
        Name = name_
    End Sub
    Public Overrides ReadOnly Property Length As Long
        Get
            Return _length
        End Get
    End Property
    Public Overrides ReadOnly Property BadBytes As Long
        Get
            Return _whole.BadBytes
        End Get
    End Property
    Public Overrides Function ReadAt(offset As Long, buffer As Byte(), index As Integer, count As Integer) As Integer
        If offset < 0 OrElse offset >= _length Then Return 0
        Return _whole.ReadAt(Start + offset, buffer, index, CInt(Math.Min(count, _length - offset)))
    End Function
End Class

''' <summary>Pieces of a source one after the other as if they were one, for example all the free space of a drive.</summary>
Public Class JoinedSource
    Inherits BlockSource
    Private ReadOnly _whole As BlockSource
    Private ReadOnly _parts As Extent()
    Private ReadOnly _starts As Long()
    Private ReadOnly _length As Long
    Public Sub New(whole As BlockSource, parts As IEnumerable(Of Extent))
        _whole = whole
        _parts = parts.Where(Function(p) p.Length > 0).ToArray()
        ReDim _starts(Math.Max(0, _parts.Length - 1))
        Dim at = 0L
        For i = 0 To _parts.Length - 1
            _starts(i) = at
            at += _parts(i).Length
        Next
        _length = at
        SectorSize = whole.SectorSize
        Name = whole.Name
    End Sub
    Public Overrides ReadOnly Property Length As Long
        Get
            Return _length
        End Get
    End Property
    Private Function IndexOf(offset As Long) As Integer
        Dim i = Array.BinarySearch(_starts, offset)
        Return If(i >= 0, i, (Not i) - 1)
    End Function
    Public Overrides Function ReadAt(offset As Long, buffer As Byte(), index As Integer, count As Integer) As Integer
        If offset < 0 OrElse offset >= _length Then Return 0
        Dim i = IndexOf(offset), done = 0
        While done < count AndAlso i < _parts.Length
            Dim inside = offset + done - _starts(i), n = CInt(Math.Min(count - done, _parts(i).Length - inside))
            If _parts(i).IsHole Then
                Array.Clear(buffer, index + done, n)
            Else
                Dim got = _whole.ReadAt(_parts(i).Offset + inside, buffer, index + done, n)
                If got < n Then Return done + Math.Max(0, got)
            End If
            done += n
            i += 1
        End While
        Return done
    End Function
    ''' <summary>Where a range of this view really is on the disk.</summary>
    Public Function Map(offset As Long, count As Long) As Extent()
        Dim out As New List(Of Extent)
        If offset < 0 OrElse offset >= _length Then Return out.ToArray()
        Dim i = IndexOf(offset)
        While count > 0 AndAlso i < _parts.Length
            Dim inside = offset - _starts(i), n = Math.Min(count, _parts(i).Length - inside)
            Dim at = If(_parts(i).IsHole, -1L, _parts(i).Offset + inside)
            If at >= 0 AndAlso out.Count > 0 AndAlso Not out(out.Count - 1).IsHole AndAlso out(out.Count - 1).Offset + out(out.Count - 1).Length = at Then
                out(out.Count - 1) = New Extent(out(out.Count - 1).Offset, out(out.Count - 1).Length + n)
            Else
                out.Add(New Extent(at, n))
            End If
            offset += n
            count -= n
            i += 1
        End While
        Return out.ToArray()
    End Function
End Class

''' <summary>Many small reads near each other, with one buffer. Not for several threads.</summary>
Public Class Reader
    Private ReadOnly _source As BlockSource
    Private ReadOnly _buffer As Byte()
    Private _at As Long = -1
    Private _count As Integer
    Public ReadOnly Property Length As Long
    Public Sub New(source As BlockSource, Optional size As Integer = 262144)
        _source = source
        Length = source.Length
        ReDim _buffer(size - 1)
    End Sub
    Private Function Load(offset As Long, need As Integer) As Boolean
        If offset < 0 OrElse offset + need > Length Then Return False
        If _at >= 0 AndAlso offset >= _at AndAlso offset + need <= _at + _count Then Return True
        _at = offset And Not 4095L
        _count = _source.ReadAt(_at, _buffer, 0, CInt(Math.Min(_buffer.Length, Length - _at)))
        Return offset + need <= _at + _count
    End Function
    ''' <summary>One byte, or -1 after the end.</summary>
    Public Function At(offset As Long) As Integer
        If offset >= _at AndAlso offset < _at + _count AndAlso _at >= 0 Then Return _buffer(CInt(offset - _at))
        If Not Load(offset, 1) Then Return -1
        Return _buffer(CInt(offset - _at))
    End Function
    ''' <summary>Exactly count bytes, or an empty array.</summary>
    Public Function Take(offset As Long, count As Integer) As Byte()
        If count <= 0 OrElse count > 134217728 OrElse offset < 0 OrElse offset + count > Length Then Return Array.Empty(Of Byte)()
        Dim b(count - 1) As Byte
        If count > _buffer.Length - 4096 Then
            If _source.ReadAt(offset, b, 0, count) < count Then Return Array.Empty(Of Byte)()
            Return b
        End If
        If Not Load(offset, count) Then Return Array.Empty(Of Byte)()
        Array.Copy(_buffer, CInt(offset - _at), b, 0, count)
        Return b
    End Function
    ''' <summary>The first place of a byte value from offset on, before the limit; -1 when there is none.</summary>
    Public Function Find(offset As Long, limit As Long, value As Byte) As Long
        limit = Math.Min(limit, Length)
        While offset < limit
            If Not Load(offset, 1) Then Return -1
            Dim from = CInt(offset - _at), n = CInt(Math.Min(_count - from, limit - offset))
            Dim i = Array.IndexOf(_buffer, value, from, n)
            If i >= 0 Then Return _at + i
            offset += n
        End While
        Return -1
    End Function
End Class
