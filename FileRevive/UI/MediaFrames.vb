Imports System.Drawing
Imports System.Drawing.Imaging
Imports System.IO
Imports System.Runtime.InteropServices
Imports System.Runtime.InteropServices.ComTypes

''' <summary>
''' Gives a found file to Windows as if it were open, straight from its place on the disk. A copy in a temporary folder
''' could overwrite the very files that are still to be found, so the preview never makes one.
''' </summary>
<ComVisible(True)>
Friend Class ComStream
    Implements ComTypes.IStream
    Private ReadOnly _stream As Stream
    Public Sub New(s As Stream)
        _stream = s
    End Sub
    Public Sub Read(pv As Byte(), cb As Integer, pcbRead As IntPtr) Implements ComTypes.IStream.Read
        Dim n = 0
        SyncLock _stream
            Try
                n = _stream.Read(pv, 0, cb)
            Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is ObjectDisposedException
            End Try
        End SyncLock
        If pcbRead <> IntPtr.Zero Then Marshal.WriteInt32(pcbRead, n)
    End Sub
    Public Sub Seek(dlibMove As Long, dwOrigin As Integer, plibNewPosition As IntPtr) Implements ComTypes.IStream.Seek
        Dim at = 0L
        SyncLock _stream
            at = _stream.Seek(dlibMove, CType(dwOrigin, SeekOrigin))
        End SyncLock
        If plibNewPosition <> IntPtr.Zero Then Marshal.WriteInt64(plibNewPosition, at)
    End Sub
    Public Sub Stat(ByRef pstatstg As ComTypes.STATSTG, grfStatFlag As Integer) Implements ComTypes.IStream.Stat
        pstatstg = New ComTypes.STATSTG With {.type = 2, .cbSize = _stream.Length, .grfMode = 0}
    End Sub
    Private Shared Function Denied() As Exception
        Return New COMException("read only", &H80030005)
    End Function
    Public Sub Write(pv As Byte(), cb As Integer, pcbWritten As IntPtr) Implements ComTypes.IStream.Write
        Throw Denied()
    End Sub
    Public Sub SetSize(libNewSize As Long) Implements ComTypes.IStream.SetSize
        Throw Denied()
    End Sub
    Public Sub CopyTo(pstm As ComTypes.IStream, cb As Long, pcbRead As IntPtr, pcbWritten As IntPtr) Implements ComTypes.IStream.CopyTo
        Throw Denied()
    End Sub
    Public Sub Commit(grfCommitFlags As Integer) Implements ComTypes.IStream.Commit
    End Sub
    Public Sub Revert() Implements ComTypes.IStream.Revert
    End Sub
    Public Sub LockRegion(libOffset As Long, cb As Long, dwLockType As Integer) Implements ComTypes.IStream.LockRegion
        Throw Denied()
    End Sub
    Public Sub UnlockRegion(libOffset As Long, cb As Long, dwLockType As Integer) Implements ComTypes.IStream.UnlockRegion
        Throw Denied()
    End Sub
    Public Sub Clone(ByRef ppstm As ComTypes.IStream) Implements ComTypes.IStream.Clone
        Throw Denied()
    End Sub
End Class

''' <summary>
''' Pictures of a video, or the sound of a file, with the codecs of Windows (Media Foundation). To be made, used and disposed
''' on one background thread.
''' </summary>
Friend Class MediaReader
    Implements IDisposable

    <DllImport("mfplat.dll")>
    Private Shared Function MFStartup(version As Integer, flags As Integer) As Integer
    End Function
    <DllImport("mfplat.dll")>
    Private Shared Function MFCreateMFByteStreamOnStream(stream As ComTypes.IStream, ByRef result As IntPtr) As Integer
    End Function
    <DllImport("mfplat.dll")>
    Private Shared Function MFCreateAttributes(ByRef result As IntPtr, size As Integer) As Integer
    End Function
    <DllImport("mfplat.dll")>
    Private Shared Function MFCreateMediaType(ByRef result As IntPtr) As Integer
    End Function
    <DllImport("mfreadwrite.dll")>
    Private Shared Function MFCreateSourceReaderFromByteStream(stream As IntPtr, attributes As IntPtr, ByRef result As IntPtr) As Integer
    End Function

    ' only a few methods of each interface are needed: they are called by their place in its table
    Private Delegate Function GetInt(me_ As IntPtr, ByRef key As Guid, ByRef value As Integer) As Integer
    Private Delegate Function GetLong(me_ As IntPtr, ByRef key As Guid, ByRef value As Long) As Integer
    Private Delegate Function SetInt(me_ As IntPtr, ByRef key As Guid, value As Integer) As Integer
    Private Delegate Function SetGuid(me_ As IntPtr, ByRef key As Guid, ByRef value As Guid) As Integer
    Private Delegate Function [Select](me_ As IntPtr, stream As Integer, on_ As Integer) As Integer
    Private Delegate Function GetType_(me_ As IntPtr, stream As Integer, ByRef type As IntPtr) As Integer
    Private Delegate Function SetType(me_ As IntPtr, stream As Integer, reserved As IntPtr, type As IntPtr) As Integer
    Private Delegate Function SetPosition(me_ As IntPtr, ByRef format As Guid, ByRef value As PropVariant) As Integer
    Private Delegate Function ReadSample(me_ As IntPtr, stream As Integer, flags As Integer, ByRef actual As Integer, ByRef state As Integer, ByRef time As Long, ByRef sample As IntPtr) As Integer
    Private Delegate Function GetValue(me_ As IntPtr, stream As Integer, ByRef key As Guid, ByRef value As PropVariant) As Integer
    Private Delegate Function GetPointer(me_ As IntPtr, ByRef result As IntPtr) As Integer
    Private Delegate Function LockBuffer(me_ As IntPtr, ByRef data As IntPtr, ByRef largest As Integer, ByRef length As Integer) As Integer
    Private Delegate Function Plain(me_ As IntPtr) As Integer

    <StructLayout(LayoutKind.Sequential)>
    Private Structure PropVariant
        Public Type As Short
        Public A, B, C As Short
        Public Value As Long
        Public More As Long
    End Structure

    Private Shared ReadOnly MajorType As New Guid("48eba18e-f8c9-4687-bf11-0a74c9f96a8f"), SubType As New Guid("f7e34c9a-42e8-4714-b74b-cb29d72c35e5")
    Private Shared ReadOnly Video As New Guid("73646976-0000-0010-8000-00AA00389B71"), Audio As New Guid("73647561-0000-0010-8000-00AA00389B71")
    Private Shared ReadOnly Rgb32 As New Guid("00000016-0000-0010-8000-00AA00389B71"), Pcm As New Guid("00000001-0000-0010-8000-00AA00389B71")
    Private Shared ReadOnly FrameSize As New Guid("1652c33d-d6b2-4012-b834-72030849a37d"), Stride As New Guid("644b4e48-1e02-4516-b0eb-c01ca9d49ac6"), Rotation As New Guid("c380465d-2271-428c-9b83-ecea3b4a85c1")
    Private Shared ReadOnly Processing As New Guid("fb394f3d-ccf1-42ee-bbb3-f9b845d5681d"), LengthKey As New Guid("6c990d33-bb8e-477a-8598-0d5d96fcd88a")
    Private Shared ReadOnly Rate As New Guid("5faeeae7-0290-4c31-9e8a-c534f68d9dba"), Channels As New Guid("37e48bf5-645e-4c5b-89de-ada9e29b696a"), Bits As New Guid("f2deb57f-40fa-4764-aa33-ed4f2d1ff669")
    Private Const FirstVideo As Integer = -4, FirstAudio As Integer = -3, AllStreams As Integer = -2, Source As Integer = -1

    Private _bytes, _reader As IntPtr
    Private ReadOnly _stream As Stream
    Private ReadOnly _index As Integer
    Private _width, _height, _stride, _rotation As Integer
    ''' <summary>The part of a frame that is meant to be seen: codecs work in blocks and leave a strip at the edges (1080 lines come as 1088).</summary>
    Private _seen As Rectangle
    Private Shared _started As Boolean
    Public ReadOnly Property Duration As TimeSpan

    Private Shared Function Slot(Of T As Class)(target As IntPtr, index As Integer) As T
        Return Marshal.GetDelegateForFunctionPointer(Of T)(Marshal.ReadIntPtr(Marshal.ReadIntPtr(target), index * IntPtr.Size))
    End Function
    Private Shared Sub Must(result As Integer)
        If result < 0 Then Throw New InvalidDataException("Media Foundation 0x" & result.ToString("X8"))
    End Sub
    Private Shared Sub Free(ByRef p As IntPtr)
        If p <> IntPtr.Zero Then Marshal.Release(p)
        p = IntPtr.Zero
    End Sub

    Private Delegate Function SetText(me_ As IntPtr, ByRef key As Guid, <MarshalAs(UnmanagedType.LPWStr)> value As String) As Integer
    Private Shared ReadOnly Advanced As New Guid("0f81da2c-b537-4672-a8b2-a681b17307a3"), OriginName As New Guid("fc358288-3cb6-460c-a424-b6681260375a")

    Public Shared Function Open(f As FoundFile, sound As Boolean) As MediaReader
        Try
            Return New MediaReader(f.Open(), f.Ext, sound, False)
        Catch ex As InvalidDataException When Not sound
            ' films with more than 8 bits for a colour (many phones) need the larger converter of Windows
            Return New MediaReader(f.Open(), f.Ext, sound, True)
        End Try
    End Function

    Private Sub New(content As Stream, ext As String, sound As Boolean, more As Boolean)
        _stream = content
        _index = If(sound, FirstAudio, FirstVideo)
        If Not _started Then Must(MFStartup(&H20070, 0))
        _started = True
        Dim options = IntPtr.Zero, type = IntPtr.Zero
        Try
            Must(MFCreateMFByteStreamOnStream(New ComStream(content), _bytes))
            ' Windows chooses the reader by the ending of a name; there is no name in a stream, so it is told
            Dim attributes = IntPtr.Zero, wanted As New Guid("2cd2d921-c447-44a7-a13c-4adabfc247e3")
            If Marshal.QueryInterface(_bytes, wanted, attributes) >= 0 Then
                Dim ignored = Slot(Of SetText)(attributes, 25)(attributes, OriginName, "preview." & ext)
                Free(attributes)
            End If
            Must(MFCreateAttributes(options, 1))
            Must(Slot(Of SetInt)(options, 21)(options, If(more, Advanced, Processing), 1))
            Must(MFCreateSourceReaderFromByteStream(_bytes, options, _reader))
            Dim choose = Slot(Of [Select])(_reader, 4)
            choose(_reader, AllStreams, 0)
            Must(choose(_reader, _index, 1))
            Must(MFCreateMediaType(type))
            Dim put = Slot(Of SetGuid)(type, 24)
            Must(put(type, MajorType, If(sound, Audio, Video)))
            Must(put(type, SubType, If(sound, Pcm, Rgb32)))
            If sound Then Must(Slot(Of SetInt)(type, 21)(type, Bits, 16))
            Must(Slot(Of SetType)(_reader, 7)(_reader, _index, IntPtr.Zero, type))
            Dim v As New PropVariant
            If Slot(Of GetValue)(_reader, 12)(_reader, Source, LengthKey, v) >= 0 AndAlso v.Value > 0 Then _Duration = TimeSpan.FromTicks(v.Value)
            If Not sound Then ReadShape()
        Catch
            Dispose()
            Throw
        Finally
            Free(type)
            Free(options)
        End Try
    End Sub

    Private Sub ReadShape()
        Dim type = IntPtr.Zero, size = 0L, value = 0
        Must(Slot(Of GetType_)(_reader, 6)(_reader, _index, type))
        Try
            Must(Slot(Of GetLong)(type, 8)(type, FrameSize, size))
            _width = CInt(size >> 32)
            _height = CInt(size And &H7FFFFFFF)
            If _width < 1 OrElse _height < 1 OrElse _width > 16384 OrElse _height > 16384 Then Throw New InvalidDataException("frame size")
            ' RGB without a stated direction is stored from the bottom up
            _stride = If(Slot(Of GetInt)(type, 7)(type, Stride, value) >= 0 AndAlso value <> 0, value, -_width * 4)
            _rotation = If(Slot(Of GetInt)(type, 7)(type, Rotation, value) >= 0, value, _rotation)
            _seen = New Rectangle(0, 0, _width, _height)
            Crop(type)
        Finally
            Free(type)
        End Try
        ' the direction phones write down is in the original type of the stream
        If Slot(Of GetNative)(_reader, 5)(_reader, _index, 0, type) >= 0 Then
            If _rotation = 0 AndAlso Slot(Of GetInt)(type, 7)(type, Rotation, value) >= 0 Then _rotation = value
            If _seen.Width = _width AndAlso _seen.Height = _height Then
                Crop(type)
                If Slot(Of GetLong)(type, 8)(type, FrameSize, size) >= 0 Then
                    Dim w = CInt(size >> 32), h = CInt(size And &H7FFFFFFF)
                    If w > 0 AndAlso h > 0 AndAlso w <= _seen.Width AndAlso h <= _seen.Height AndAlso _width - w < 32 AndAlso _height - h < 32 Then _seen = New Rectangle(_seen.X, _seen.Y, w, h)
                End If
            End If
            Free(type)
        End If
    End Sub
    ''' <summary>Reads the visible area that a type of video states, when it fits in the frame.</summary>
    Private Sub Crop(type As IntPtr)
        Dim b(15) As Byte, n = 0
        If Slot(Of GetBlob)(type, 15)(type, Aperture, b, 16, n) < 0 OrElse n <> 16 Then Return
        Dim r As New Rectangle(BitConverter.ToInt16(b, 2), BitConverter.ToInt16(b, 6), BitConverter.ToInt32(b, 8), BitConverter.ToInt32(b, 12))
        If r.X >= 0 AndAlso r.Y >= 0 AndAlso r.Width > 0 AndAlso r.Height > 0 AndAlso r.Width <= _width - r.X AndAlso r.Height <= _height - r.Y Then _seen = r
    End Sub
    Private Delegate Function GetBlob(me_ As IntPtr, ByRef key As Guid, <Out> value As Byte(), size As Integer, ByRef length As Integer) As Integer
    Private Shared ReadOnly Aperture As New Guid("d7388766-18fe-48c6-a177-ee894867c8c4")
    Private Delegate Function GetNative(me_ As IntPtr, stream As Integer, index As Integer, ByRef type As IntPtr) As Integer

    Public Function Seek(at As TimeSpan) As Boolean
        Dim v As New PropVariant With {.Type = 20, .Value = at.Ticks}      ' VT_I8
        Return Slot(Of SetPosition)(_reader, 8)(_reader, Guid.Empty, v) >= 0
    End Function

    ''' <summary>The next piece; use gets the memory and its length. False at the end.</summary>
    Private Function NextPiece(ByRef time As TimeSpan, use As Action(Of IntPtr, Integer)) As Boolean
        Dim read = Slot(Of ReadSample)(_reader, 9)
        For attempt = 1 To 2000
            Dim actual = 0, state = 0, ticks = 0L, sample = IntPtr.Zero
            Must(read(_reader, _index, 0, actual, state, ticks, sample))
            Try
                If (state And &H20) <> 0 AndAlso _index = FirstVideo Then ReadShape()
                If sample <> IntPtr.Zero Then
                    time = TimeSpan.FromTicks(ticks)
                    Dim buffer = IntPtr.Zero, data = IntPtr.Zero, largest = 0, length = 0
                    Must(Slot(Of GetPointer)(sample, 41)(sample, buffer))
                    Try
                        Must(Slot(Of LockBuffer)(buffer, 3)(buffer, data, largest, length))
                        Try
                            use(data, length)
                        Finally
                            Slot(Of Plain)(buffer, 4)(buffer)
                        End Try
                    Finally
                        Free(buffer)
                    End Try
                    Return True
                End If
                If (state And 3) <> 0 Then Return False          ' the end, or an error
            Finally
                Free(sample)
            End Try
        Next
        Return False
    End Function

    ''' <summary>The next picture, not larger than limit; Nothing at the end. wanted decides by its time if it is worth drawing.</summary>
    Public Function NextFrame(limit As Integer, ByRef time As TimeSpan, wanted As Func(Of TimeSpan, Boolean)) As Bitmap
        While True
            Dim result As Bitmap = Nothing, at = TimeSpan.Zero, skip = False
            If Not NextPiece(at, Sub(data, length)
                                     If Not wanted(at) Then
                                         skip = True
                                         Return
                                     End If
                                     Dim row = Math.Abs(_stride)
                                     If CLng(row) * _height > length Then row = length \ _height
                                     If row < _width * 4 Then Return
                                     Dim first = If(_stride < 0, data + row * (_height - 1), data)
                                     Using full As New Bitmap(_width, _height, If(_stride < 0, -row, row), PixelFormat.Format32bppRgb, first)
                                         Dim k = Math.Min(1.0, limit / Math.Max(_seen.Width, _seen.Height))
                                         result = New Bitmap(Math.Max(1, CInt(_seen.Width * k)), Math.Max(1, CInt(_seen.Height * k)), PixelFormat.Format32bppRgb)
                                         Using g = Graphics.FromImage(result)
                                             g.InterpolationMode = Drawing2D.InterpolationMode.Bilinear
                                             g.PixelOffsetMode = Drawing2D.PixelOffsetMode.Half
                                             g.DrawImage(full, New Rectangle(0, 0, result.Width, result.Height), _seen, GraphicsUnit.Pixel)
                                         End Using
                                     End Using
                                 End Sub) Then Return Nothing
            time = at
            If skip Then Continue While
            If result IsNot Nothing Then
                Select Case _rotation
                    Case 90 : result.RotateFlip(RotateFlipType.Rotate90FlipNone)
                    Case 180 : result.RotateFlip(RotateFlipType.Rotate180FlipNone)
                    Case 270 : result.RotateFlip(RotateFlipType.Rotate270FlipNone)
                End Select
            End If
            Return result
        End While
        Return Nothing
    End Function

    ''' <summary>The beginning of the sound as a WAV file in memory.</summary>
    Public Function ReadWav(seconds As Integer) As Byte()
        Dim type = IntPtr.Zero, hz = 0, count = 0
        Must(Slot(Of GetType_)(_reader, 6)(_reader, _index, type))
        Slot(Of GetInt)(type, 7)(type, Rate, hz)
        Slot(Of GetInt)(type, 7)(type, Channels, count)
        Free(type)
        If hz <= 0 OrElse count <= 0 OrElse count > 8 Then Throw New InvalidDataException("sound format")
        Dim out As New MemoryStream(), w As New BinaryWriter(out), limit = CLng(hz) * count * 2 * seconds, time = TimeSpan.Zero
        out.Position = 44
        While out.Length < limit
            If Not NextPiece(time, Sub(data, length)
                                       Dim b(length - 1) As Byte
                                       Marshal.Copy(data, b, 0, length)
                                       out.Write(b, 0, length)
                                   End Sub) Then Exit While
        End While
        If out.Length <= 44 Then Throw New InvalidDataException("no sound")
        out.Position = 0
        w.Write(System.Text.Encoding.ASCII.GetBytes("RIFF")) : w.Write(CInt(out.Length - 8)) : w.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt ")) : w.Write(16)
        w.Write(CShort(1)) : w.Write(CShort(count)) : w.Write(hz) : w.Write(hz * count * 2) : w.Write(CShort(count * 2)) : w.Write(CShort(16))
        w.Write(System.Text.Encoding.ASCII.GetBytes("data")) : w.Write(CInt(out.Length - 44))
        Return out.ToArray()
    End Function

    Public Sub Dispose() Implements IDisposable.Dispose
        Free(_reader)
        Free(_bytes)
        _stream.Dispose()
    End Sub
End Class
