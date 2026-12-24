Imports System.Collections.Generic
Imports System.ComponentModel
Imports System.IO
Imports System.Linq
Imports System.Runtime.InteropServices
Imports Microsoft.Win32.SafeHandles

''' <summary>A drive letter or a whole disk that can be searched.</summary>
Public Class Place
    Public Property Path As String = ""
    ''' <summary>"C:" or "".</summary>
    Public Property Letter As String = ""
    Public Property Title As String = ""
    Public Property Detail As String = ""
    Public Property Size As Long
    Public Property DiskNumber As Integer = -1
    Public Property IsUsb As Boolean
    ''' <summary>An SSD that is told about deletions and erases the place.</summary>
    Public Property Trims As Boolean
    Public Property IsWhole As Boolean
    Public Property Image As String = ""

    Public Function Open() As BlockSource
        Return If(Image <> "", DirectCast(New ImageSource(Image), BlockSource), New RawDevice(Path, Title))
    End Function
End Class

''' <summary>A drive or disk of Windows, opened for reading only.</summary>
Public Class RawDevice
    Inherits BlockSource

    <DllImport("kernel32.dll", CharSet:=CharSet.Unicode, SetLastError:=True)>
    Friend Shared Function CreateFile(name As String, access As UInteger, share As UInteger, security As IntPtr, creation As UInteger, flags As UInteger, template As IntPtr) As SafeFileHandle
    End Function
    <DllImport("kernel32.dll", SetLastError:=True)>
    Private Shared Function ReadFile(handle As SafeFileHandle, buffer As IntPtr, count As Integer, ByRef done As Integer, overlapped As IntPtr) As Boolean
    End Function
    <DllImport("kernel32.dll", SetLastError:=True)>
    Private Shared Function SetFilePointerEx(handle As SafeFileHandle, distance As Long, ByRef position As Long, method As Integer) As Boolean
    End Function
    <DllImport("kernel32.dll", SetLastError:=True)>
    Friend Shared Function DeviceIoControl(handle As SafeFileHandle, code As UInteger, input As Byte(), inputSize As Integer, output As Byte(), outputSize As Integer, ByRef done As Integer, overlapped As IntPtr) As Boolean
    End Function

    Private Const GenericRead As UInteger = &H80000000UI
    Private ReadOnly _handle As SafeFileHandle
    Private ReadOnly _length As Long
    Private ReadOnly _lock As New Object()
    Private _bad As Long

    Public Sub New(path As String, name_ As String)
        Name = name_
        _handle = CreateFile(path, GenericRead, 7, IntPtr.Zero, 3, 0, IntPtr.Zero)
        If _handle.IsInvalid Then
            Dim code = Marshal.GetLastWin32Error()
            Throw New IOException(If(code = 5, Tr("Windows did not allow reading {0}. Start LostTrace as administrator.", name_), New Win32Exception(code).Message))
        End If
        Dim geometry = Ask(_handle, &H700A0UI, Nothing, 256)          ' IOCTL_DISK_GET_DRIVE_GEOMETRY_EX
        If geometry IsNot Nothing AndAlso U32(geometry, 20) >= 512 AndAlso U32(geometry, 20) <= 65536 Then SectorSize = CInt(U32(geometry, 20))
        Dim unused = Ask(_handle, &H90083UI, Nothing, 0)              ' FSCTL_ALLOW_EXTENDED_DASD_IO: up to the last sector
        Dim size = Ask(_handle, &H7405CUI, Nothing, 8)                ' IOCTL_DISK_GET_LENGTH_INFO
        If size IsNot Nothing Then
            _length = I64(size, 0)
        Else
            ' some snapshots do not answer that: the first sector says how large the volume is
            _length = Long.MaxValue
            Dim boot(4095) As Byte
            If Raw(0, boot, 4096) > 0 AndAlso Has(boot, 3, "NTFS    ") Then _length = I64(boot, 40) * U16(boot, 11) Else _length = 0
        End If
        If _length <= 0 Then
            _handle.Dispose()
            Throw New IOException(Tr("{0} is empty: no card or disk is in it.", name_))
        End If
    End Sub

    Friend Shared Function Ask(handle As SafeFileHandle, code As UInteger, input As Byte(), size As Integer) As Byte()
        Dim output(Math.Max(1, size) - 1) As Byte, n = 0
        If Not DeviceIoControl(handle, code, input, If(input Is Nothing, 0, input.Length), output, size, n, IntPtr.Zero) Then Return Nothing
        Return output
    End Function

    Public Overrides ReadOnly Property Length As Long
        Get
            Return _length
        End Get
    End Property
    Public Overrides ReadOnly Property BadBytes As Long
        Get
            Return _bad
        End Get
    End Property

    ''' <summary>One read of whole sectors; -1 when the disk reports an error.</summary>
    Private Function Raw(offset As Long, buffer As Byte(), count As Integer) As Integer
        Dim position = 0L, n = 0, pin = GCHandle.Alloc(buffer, GCHandleType.Pinned)
        Try
            SyncLock _lock
                If Not SetFilePointerEx(_handle, offset, position, 0) Then Return -1
                Return If(ReadFile(_handle, pin.AddrOfPinnedObject(), count, n, IntPtr.Zero), n, -1)
            End SyncLock
        Finally
            pin.Free()
        End Try
    End Function

    Public Overrides Function ReadAt(offset As Long, buffer As Byte(), index As Integer, count As Integer) As Integer
        If offset < 0 OrElse offset >= _length OrElse count <= 0 Then Return 0
        count = CInt(Math.Min(count, _length - offset))
        Dim first = offset \ SectorSize * SectorSize, last = Math.Min(_length, (offset + count + SectorSize - 1) \ SectorSize * SectorSize)
        If index = 0 AndAlso first = offset AndAlso last = offset + count Then Return Careful(first, buffer, count)
        Dim whole(CInt(last - first) - 1) As Byte, n = Careful(first, whole, whole.Length), usable = CInt(Math.Max(0, Math.Min(count, n - (offset - first))))
        Array.Copy(whole, CInt(offset - first), buffer, index, usable)
        Return usable
    End Function

    ''' <summary>When a large read fails, smaller ones find the bad sectors; only those become zeros.</summary>
    Private Function Careful(offset As Long, buffer As Byte(), count As Integer) As Integer
        Dim n = Raw(offset, buffer, count)
        If n = count Then Return n
        Dim done = Math.Max(0, n) \ SectorSize * SectorSize, step_ = 65536
        While done < count
            Dim want = Math.Min(step_, count - done), small(want - 1) As Byte
            Dim got = Raw(offset + done, small, want)
            If got = want Then
                Array.Copy(small, 0, buffer, done, want)
                done += want
            ElseIf want > SectorSize Then
                For i = 0 To want - 1 Step SectorSize
                    Dim one(SectorSize - 1) As Byte, size = Math.Min(SectorSize, want - i)
                    If Raw(offset + done + i, one, SectorSize) = SectorSize Then
                        Array.Copy(one, 0, buffer, done + i, size)
                    Else
                        Array.Clear(buffer, done + i, size)
                        _bad += size
                    End If
                Next
                done += want
            Else
                Array.Clear(buffer, done, want)
                _bad += want
                done += want
            End If
            If _handle.IsClosed Then Return done
        End While
        Return count
    End Function

    Public Overrides Sub Dispose()
        _handle.Dispose()
    End Sub
End Class

Public Module Devices

    ''' <summary>The tests put sample drives here.</summary>
    Public Property Samples As List(Of Place)

    Private Function Query(handle As SafeFileHandle, property_ As Integer, size As Integer) As Byte()
        Return RawDevice.Ask(handle, &H2D1400UI, {CByte(property_), 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0}, size)      ' IOCTL_STORAGE_QUERY_PROPERTY
    End Function

    Private Function Describe(p As Place) As String
        Dim model = ""
        ' opening without any access right is enough for questions
        Using h = RawDevice.CreateFile(p.Path, 0, 7, IntPtr.Zero, 3, 0, IntPtr.Zero)
            If h.IsInvalid Then Return ""
            Dim number = RawDevice.Ask(h, &H2D1080UI, Nothing, 12)
            If number IsNot Nothing Then p.DiskNumber = CInt(U32(number, 4))
            Dim d = Query(h, 0, 1024)
            If d IsNot Nothing Then
                For Each at In {CInt(U32(d, 12)), CInt(U32(d, 16))}
                    If at <= 0 OrElse at >= d.Length Then Continue For
                    Dim ends = Array.IndexOf(d, CByte(0), at)
                    If ends > at Then model = (model & " " & Ascii(d, at, ends - at).Trim()).Trim()
                Next
                p.IsUsb = U32(d, 28) = 7
            End If
            Dim trim = Query(h, 8, 12), seek = Query(h, 7, 12)
            p.Trims = trim IsNot Nothing AndAlso trim(8) <> 0
            If seek IsNot Nothing Then model = (model & " · " & If(seek(8) = 0, "SSD", "HDD")).Trim(" "c, "·"c)
        End Using
        Return model
    End Function

    Public Function Drives() As List(Of Place)
        If Samples IsNot Nothing Then Return Samples.Where(Function(s) Not s.IsWhole).ToList()
        Dim out As New List(Of Place)
        For Each d In DriveInfo.GetDrives()
            If d.DriveType <> DriveType.Fixed AndAlso d.DriveType <> DriveType.Removable Then Continue For
            Dim letter_ = d.Name.TrimEnd("\"c), p As New Place With {.Path = "\\.\" & letter_, .Letter = letter_}
            Dim parts As New List(Of String), label = ""
            Try
                If d.IsReady Then
                    label = d.VolumeLabel
                    p.Size = d.TotalSize
                    parts.Add(d.DriveFormat)
                    parts.Add(Fmt.Bytes(d.TotalSize))
                Else
                    parts.Add(Tr("cannot be opened by Windows"))
                End If
            Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
                parts.Add(Tr("cannot be opened by Windows"))
            End Try
            Dim model = Describe(p)
            If model <> "" Then parts.Add(model)
            p.Title = letter_ & If(label = "", "", "  " & label)
            p.Detail = String.Join(" · ", parts)
            out.Add(p)
        Next
        Return out
    End Function

    Public Function Disks() As List(Of Place)
        If Samples IsNot Nothing Then Return Samples.Where(Function(s) s.IsWhole).ToList()
        Dim out As New List(Of Place)
        For i = 0 To 31
            Dim p As New Place With {.Path = "\\.\PhysicalDrive" & i, .IsWhole = True, .Title = Tr("Disk {0}", i)}
            Dim model = Describe(p)
            If p.DiskNumber < 0 AndAlso model = "" Then Continue For
            p.DiskNumber = i
            Try
                Using s = p.Open()
                    p.Size = s.Length
                End Using
            Catch ex As IOException
                Continue For
            End Try
            p.Detail = String.Join(" · ", {Fmt.Bytes(p.Size), model}.Where(Function(x) x <> ""))
            out.Add(p)
        Next
        Return out
    End Function

    ''' <summary>The number of the disk a folder is on; -1 = not known (network).</summary>
    Public Function DiskOf(folder As String) As Integer
        Dim root = Path.GetPathRoot(Path.GetFullPath(folder))
        If root.Length < 2 OrElse root(1) <> ":"c Then Return -1
        Dim p As New Place With {.Path = "\\.\" & root.Substring(0, 2)}
        Describe(p)
        Return p.DiskNumber
    End Function

    <DllImport("kernel32.dll", CharSet:=CharSet.Unicode, SetLastError:=True)>
    Private Function GetVolumeNameForVolumeMountPoint(mount As String, name As Text.StringBuilder, size As Integer) As Boolean
    End Function

    ''' <summary>The snapshots (restore points, backups) Windows keeps of a drive, newest first.</summary>
    Public Function Snapshots(letter As String) As List(Of (Source As BlockSource, Time As Date))
        Dim out As New List(Of (Source As BlockSource, Time As Date))
        Try
            Dim name As New Text.StringBuilder(64)
            If Not GetVolumeNameForVolumeMountPoint(letter & "\", name, 64) Then Return out
            Using search As New Management.ManagementObjectSearcher("SELECT DeviceObject, VolumeName, InstallDate FROM Win32_ShadowCopy")
                For Each item As Management.ManagementObject In search.Get()
                    If Not String.Equals(CStr(item("VolumeName")), name.ToString(), StringComparison.OrdinalIgnoreCase) Then Continue For
                    Dim time = Management.ManagementDateTimeConverter.ToDateTime(CStr(item("InstallDate"))).ToUniversalTime()
                    Try
                        out.Add((New RawDevice(CStr(item("DeviceObject")), "snapshot"), time))
                    Catch ex As IOException
                        Log.Write("Could not open a snapshot", ex)
                    End Try
                Next
            End Using
        Catch ex As Exception When TypeOf ex Is Management.ManagementException OrElse TypeOf ex Is COMException OrElse TypeOf ex Is UnauthorizedAccessException OrElse TypeOf ex Is PlatformNotSupportedException
            Log.Write("Could not list the snapshots", ex)
        End Try
        Return out.OrderByDescending(Function(s) s.Time).ToList()
    End Function
End Module
