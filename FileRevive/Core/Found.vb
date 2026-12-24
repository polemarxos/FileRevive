Imports System.Collections.Generic
Imports System.IO
Imports System.Linq

''' <summary>How a file was found.</summary>
Public Enum Method
    ''' <summary>In a snapshot Windows had kept (restore point, backup).</summary>
    Snapshot
    ''' <summary>Its entry is still in the drive's list of files.</summary>
    FileTable
    ''' <summary>An old piece of a file list, for example from before a format.</summary>
    LostRecord
    ''' <summary>Recognised by its contents in the free space.</summary>
    Contents
End Enum

Public Enum State
    ''' <summary>Nothing was written over it and its contents are of the right type.</summary>
    Excellent
    ''' <summary>Nothing was written over it.</summary>
    Good
    ''' <summary>Other files use a part of its place.</summary>
    Partial_
    ''' <summary>Overwritten, or erased by the SSD.</summary>
    Lost
End Enum

Public Enum Kind
    Photo
    Video
    Sound
    Document
    Archive
    Other
End Enum

Public Class FoundFile
    Public Property Name As String = ""
    ''' <summary>Without the drive: "Users\Maria\Pictures". "" = top of the drive or not known.</summary>
    Public Property Folder As String = ""
    Public Property Size As Long
    Public Property Created As Date?
    Public Property Modified As Date?
    Public Property DeletedAt As Date?
    Public Property Method As Method
    Public Property State As State = State.Good
    ''' <summary>True when the place reads as zeros: usually TRIM on an SSD.</summary>
    Public Property Erased As Boolean
    Public Property Encrypted As Boolean
    ''' <summary>0 to 1: how much of its place other files use now.</summary>
    Public Property Reused As Double
    Public Property Extents As Extent() = Array.Empty(Of Extent)()
    Public Property Resident As Byte()
    ''' <summary>NTFS compression: size of a unit in bytes, 0 = not compressed.</summary>
    Public Property CompressionUnit As Integer
    Public Property ClusterSize As Integer
    ''' <summary>After this place the file reads as zeros (NTFS).</summary>
    Public Property Written As Long = Long.MaxValue
    Public Property Source As BlockSource
    Public Property RecordNumber As Long = -1
    Public Property Sequence As Integer
    ''' <summary>Chosen in the list.</summary>
    Public Property Ticked As Boolean

    Private _named, _ext As String
    Private _group As Kind
    Public ReadOnly Property Ext As String
        Get
            If _named IsNot Name Then
                _named = Name
                Dim dot = Name.LastIndexOf("."c)
                _ext = If(dot > 0 AndAlso Name.Length - dot <= 12, Name.Substring(dot + 1).ToLowerInvariant(), "")
                _group = Kinds.Of_(_ext)
            End If
            Return _ext
        End Get
    End Property
    Public ReadOnly Property Kind As Kind
        Get
            Dim unused = Ext
            Return _group
        End Get
    End Property

    ''' <summary>Files of Windows and programs, which nobody looks for: hidden in the list at first.</summary>
    Public ReadOnly Property IsSystem As Boolean
        Get
            ' asked again and again for a million files
            If _system = 0 Then _system = If(LooksLikeSystem(), CByte(1), CByte(2))
            Return _system = 1
        End Get
    End Property
    Private _system As Byte
    Private Shared ReadOnly SystemFolders As String() = {"Windows\", "Windows.old\", "Program Files\", "Program Files (x86)\", "ProgramData\", "$Extend\", "System Volume Information\", "$WinREAgent\", "$Windows.~", "Recovery\"}
    Private Function LooksLikeSystem() As Boolean
        If Method = Method.Contents Then Return False
        Dim f = Folder & "\"
        For Each s In SystemFolders
            If f.StartsWith(s, StringComparison.OrdinalIgnoreCase) Then Return True
        Next
        Return f.Contains("\AppData\", StringComparison.OrdinalIgnoreCase) OrElse f.Contains("\$RmMetadata\", StringComparison.OrdinalIgnoreCase) OrElse
               (Name.StartsWith("$I", StringComparison.Ordinal) AndAlso f.StartsWith("$Recycle.Bin", StringComparison.OrdinalIgnoreCase)) OrElse Ext = "tmp"
    End Function

    Public Function Open() As Stream
        If Resident IsNot Nothing Then Return New MemoryStream(Resident, 0, CInt(Math.Min(Size, Resident.Length)), False)
        If CompressionUnit > 0 Then Return New NtfsCompressedStream(Me)
        Return New ExtentStream(Source, Extents, Size, Written)
    End Function

    Public Function Head(count As Integer) As Byte()
        Dim b(CInt(Math.Min(count, Math.Max(0, Size))) - 1) As Byte
        Using s = Open()
            Dim n = s.ReadAtLeast(b, b.Length, False)
            If n < b.Length Then Array.Resize(b, n)
        End Using
        Return b
    End Function
End Class

Public Module Kinds
    Private ReadOnly Table As Dictionary(Of String, Kind) = Make()
    Private Function Make() As Dictionary(Of String, Kind)
        Dim d As New Dictionary(Of String, Kind)
        For Each p In {(Kind.Photo, "jpg jpeg jfif png gif bmp webp heic heif avif tif tiff cr2 cr3 nef arw dng orf rw2 raf pef srw psd svg ico jxl ai xcf"),
                       (Kind.Video, "mp4 m4v mov mkv webm avi wmv 3gp mpg mpeg ts mts m2ts vob flv asf insv lrv"),
                       (Kind.Sound, "mp3 wav flac m4a aac ogg opus oga wma aiff mid amr m4b ape"),
                       (Kind.Document, "pdf doc docx xls xlsx ppt pptx odt ods odp rtf txt csv epub mobi pub msg eml pst ost one md html htm xml vsd vsdx pages numbers key docm xlsm accdb mdb srt json"),
                       (Kind.Archive, "zip rar 7z gz tar bz2 xz iso cab img vhd vhdx vmdk")}
            For Each e In p.Item2.Split(" "c)
                d(e) = p.Item1
            Next
        Next
        Return d
    End Function
    Public Function Of_(ext As String) As Kind
        Dim k As Kind
        Return If(Table.TryGetValue(ext, k), k, Kind.Other)
    End Function
End Module

''' <summary>A deletion from the change journal of NTFS.</summary>
Public Class Deletion
    Public Property Time As Date
    Public Property Name As String = ""
    Public Property Folder As String = ""
    Public Property RecordNumber As Long
    Public Property Sequence As Integer
    ''' <summary>The found file, when there is one.</summary>
    Public Property File As FoundFile
End Class

''' <summary>The contents of a file that lies in pieces on a disk.</summary>
Public Class ExtentStream
    Inherits Stream
    Private ReadOnly _source As JoinedSource
    Private ReadOnly _size, _written As Long
    Private _at As Long
    Public Sub New(source As BlockSource, parts As Extent(), size As Long, Optional written As Long = Long.MaxValue)
        _source = New JoinedSource(source, parts)
        _size = size
        _written = written
    End Sub
    Public Overrides Function Read(buffer As Byte(), offset As Integer, count As Integer) As Integer
        count = CInt(Math.Min(count, _size - _at))
        If count <= 0 Then Return 0
        Dim n = 0
        If _at < _written Then n = Math.Max(0, _source.ReadAt(_at, buffer, offset, CInt(Math.Min(count, _written - _at))))
        ' the part that is missing or was never written reads as zeros, so the rest keeps its place
        If n < count Then Array.Clear(buffer, offset + n, count - n)
        _at += count
        Return count
    End Function
    Public Overrides ReadOnly Property CanRead As Boolean = True
    Public Overrides ReadOnly Property CanSeek As Boolean = True
    Public Overrides ReadOnly Property CanWrite As Boolean = False
    Public Overrides ReadOnly Property Length As Long
        Get
            Return _size
        End Get
    End Property
    Public Overrides Property Position As Long
        Get
            Return _at
        End Get
        Set(value As Long)
            _at = Math.Max(0, value)
        End Set
    End Property
    Public Overrides Function Seek(offset As Long, origin As SeekOrigin) As Long
        Position = If(origin = SeekOrigin.Begin, 0, If(origin = SeekOrigin.Current, _at, _size)) + offset
        Return _at
    End Function
    Public Overrides Sub Flush()
    End Sub
    Public Overrides Sub SetLength(value As Long)
        Throw New NotSupportedException()
    End Sub
    Public Overrides Sub Write(buffer As Byte(), offset As Integer, count As Integer)
        Throw New NotSupportedException()
    End Sub
End Class

''' <summary>A file that NTFS had compressed (LZNT1, in units of usually 16 clusters).</summary>
Public Class NtfsCompressedStream
    Inherits Stream
    Private ReadOnly _file As FoundFile
    Private ReadOnly _view As JoinedSource
    Private ReadOnly _holes As New List(Of Extent)
    Private ReadOnly _unit As Integer
    Private _at As Long
    Private _loaded As Long = -1
    Private _data As Byte()

    Public Sub New(file_ As FoundFile)
        _file = file_
        _view = New JoinedSource(file_.Source, file_.Extents)
        _unit = file_.CompressionUnit
        Dim at = 0L
        For Each e In file_.Extents
            If e.IsHole Then _holes.Add(New Extent(at, e.Length))
            at += e.Length
        Next
    End Sub

    Private Sub Load(unit As Long)
        If _loaded = unit Then Return
        Dim start = unit * _unit, stored = _unit
        ' in a unit the compressed data comes first and a hole fills the rest
        For Each h In _holes
            If h.Offset < start + _unit AndAlso h.Offset + h.Length > start Then
                stored = CInt(Math.Max(0, h.Offset - start))
                Exit For
            End If
        Next
        If stored = 0 Then
            _data = New Byte(_unit - 1) {}
        Else
            Dim raw(stored - 1) As Byte
            _view.ReadAt(start, raw, 0, stored)
            _data = If(stored = _unit, raw, Lznt1.Decompress(raw, _unit))
        End If
        _loaded = unit
    End Sub

    Public Overrides Function Read(buffer As Byte(), offset As Integer, count As Integer) As Integer
        Dim done = 0
        While done < count AndAlso _at < _file.Size
            If _at < _file.Written Then
                Load(_at \ _unit)
            Else
                _data = New Byte(_unit - 1) {}
                _loaded = -1
            End If
            Dim inside = CInt(_at Mod _unit), n = CInt(Math.Min(Math.Min(count - done, _unit - inside), _file.Size - _at))
            Array.Copy(_data, inside, buffer, offset + done, n)
            done += n
            _at += n
        End While
        Return done
    End Function
    Public Overrides ReadOnly Property CanRead As Boolean = True
    Public Overrides ReadOnly Property CanSeek As Boolean = True
    Public Overrides ReadOnly Property CanWrite As Boolean = False
    Public Overrides ReadOnly Property Length As Long
        Get
            Return _file.Size
        End Get
    End Property
    Public Overrides Property Position As Long
        Get
            Return _at
        End Get
        Set(value As Long)
            _at = Math.Max(0, value)
        End Set
    End Property
    Public Overrides Function Seek(offset As Long, origin As SeekOrigin) As Long
        Position = If(origin = SeekOrigin.Begin, 0, If(origin = SeekOrigin.Current, _at, _file.Size)) + offset
        Return _at
    End Function
    Public Overrides Sub Flush()
    End Sub
    Public Overrides Sub SetLength(value As Long)
        Throw New NotSupportedException()
    End Sub
    Public Overrides Sub Write(buffer As Byte(), offset As Integer, count As Integer)
        Throw New NotSupportedException()
    End Sub
End Class

Public Module Lznt1
    ''' <summary>Damaged data gives zeros for the rest instead of an exception.</summary>
    Public Function Decompress(src As Byte(), size As Integer) As Byte()
        Dim out(size - 1) As Byte, i = 0, block = 0
        While i + 2 <= src.Length AndAlso block < size
            Dim header = U16(src, i)
            If header = 0 Then Exit While
            Dim length = (header And &HFFF) + 1, ends = Math.Min(src.Length, i + 2 + length)
            i += 2
            Dim o = block
            If (header And &H8000) = 0 Then
                Array.Copy(src, i, out, o, Math.Min(Math.Min(ends - i, size - o), 4096))
            Else
                While i < ends AndAlso o < block + 4096 AndAlso o < size
                    Dim flags = src(i)
                    i += 1
                    For bit = 0 To 7
                        If i >= ends OrElse o >= size OrElse o >= block + 4096 Then Exit For
                        If (flags And (1 << bit)) = 0 Then
                            out(o) = src(i)
                            o += 1
                            i += 1
                        Else
                            If i + 1 >= src.Length Then Return out
                            Dim token = U16(src, i), shift = 12, mask = &HFFF, p = o - block - 1
                            i += 2
                            While p >= 16
                                p >>= 1
                                shift -= 1
                                mask >>= 1
                            End While
                            Dim back = (token >> shift) + 1, n = (token And mask) + 3
                            If back > o - block Then Return out
                            For k = 1 To n
                                If o >= size Then Exit For
                                out(o) = out(o - back)
                                o += 1
                            Next
                        End If
                    Next
                End While
            End If
            i = ends
            block += 4096
        End While
        Return out
    End Function
End Module
