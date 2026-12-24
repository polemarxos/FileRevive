Imports System.Collections.Generic
Imports System.Globalization
Imports System.IO
Imports System.Linq

''' <summary>A file recognised by its contents: how long it is and what it is.</summary>
Public Class Carved
    Public Size As Long
    Public Ext As String
    ''' <summary>The structure was followed to its real end.</summary>
    Public Complete As Boolean
    ''' <summary>When a photo was taken, from the photo itself.</summary>
    Public Taken As Date?
End Class

''' <summary>
''' "File carving": finds files without any list of files, from the way their contents are built. Every format is followed
''' piece by piece to its end, so the size is exact and random data that only looks like a start is refused.
''' </summary>
Public Module Carver

    Private Function Done(size As Long, ext As String, complete As Boolean) As Carved
        Return New Carved With {.Size = size, .Ext = ext, .Complete = complete}
    End Function

    ''' <summary>Quick look at the first bytes of a sector: can something start here?</summary>
    Public Function MayStart(b As Byte(), i As Integer) As Boolean
        Select Case b(i)
            Case &HFF : Return b(i + 1) = &HD8 AndAlso b(i + 2) = &HFF OrElse (b(i + 1) And &HFE) = &HFA
            Case &H89 : Return b(i + 1) = &H50 AndAlso b(i + 2) = &H4E
            Case &H47 : Return Has(b, i, "GIF8") OrElse (b(i + 188) = &H47 AndAlso b(i + 376) = &H47)
            Case &H42 : Return b(i + 1) = &H4D AndAlso b(i + 6) = 0 AndAlso b(i + 7) = 0 AndAlso b(i + 8) = 0 AndAlso b(i + 9) = 0
            Case &H52 : Return Has(b, i, "RIFF") OrElse Has(b, i, "Rar!")
            Case &H25 : Return Has(b, i, "%PDF-")
            Case &H50 : Return HasBytes(b, i, &H50, &H4B, 3, 4)
            Case &H1A : Return HasBytes(b, i, &H1A, &H45, &HDF, &HA3)
            Case &H30 : Return HasBytes(b, i, &H30, &H26, &HB2, &H75, &H8E, &H66, &HCF, &H11)
            Case &H49 : Return Has(b, i, "ID3") OrElse HasBytes(b, i, &H49, &H49, &H2A, 0) OrElse HasBytes(b, i, &H49, &H49, &H55, 0)
            Case &H4D : Return HasBytes(b, i, &H4D, &H4D, 0, &H2A) OrElse (b(i + 1) = &H5A AndAlso b(i + 0) = &H4D)
            Case &H66 : Return Has(b, i, "fLaC")
            Case &H4F : Return Has(b, i, "OggS")
            Case &H37 : Return HasBytes(b, i, &H37, &H7A, &HBC, &HAF, &H27, &H1C)
            Case &H53 : Return Has(b, i, "SQLite format 3")
            Case &H38 : Return Has(b, i, "8BPS") AndAlso b(i + 4) = 0
            Case &HD0 : Return HasBytes(b, i, &HD0, &HCF, &H11, &HE0, &HA1, &HB1, &H1A, &HE1)
            Case &H21 : Return Has(b, i, "!BDN")
            Case &H7B : Return Has(b, i, "{\rtf")
            Case 0 : Return b(i + 1) = 0 AndAlso Has(b, i + 4, "ftyp") OrElse (b(i + 4) = &H47 AndAlso b(i + 196) = &H47 AndAlso b(i + 388) = &H47)
            Case Else : Return b(i + 4) = &H47 AndAlso b(i + 196) = &H47 AndAlso b(i + 388) = &H47
        End Select
    End Function

    ''' <summary>The file that starts here, or Nothing.</summary>
    Public Function Recognise(r As Reader, at As Long) As Carved
        Dim b = r.Take(at, CInt(Math.Min(512, r.Length - at)))
        If b.Length < 32 Then Return Nothing
        Dim c As Carved = Nothing
        Select Case b(0)
            Case &HFF : c = If(b(1) = &HD8, Jpeg(r, at), Mp3(r, at, 0))
            Case &H89 : c = Png(r, at)
            Case &H47 : c = If(Has(b, 0, "GIF8"), Gif(r, at), TransportStream(r, at, 188, 0))
            Case &H42 : c = Bmp(b)
            Case &H52 : c = If(Has(b, 0, "RIFF"), Riff(r, at), Rar(r, at))
            Case &H25 : c = Pdf(r, at)
            Case &H50 : c = Zip(r, at)
            Case &H1A : c = Matroska(r, at)
            Case &H30 : c = Asf(r, at)
            Case &H49 : c = If(Has(b, 0, "ID3"), Mp3(r, at, 10 + (CLng(b(6) And 127) << 21 Or CLng(b(7) And 127) << 14 Or CLng(b(8) And 127) << 7 Or CLng(b(9) And 127))), Tiff(r, at))
            Case &H4D : c = If(b(1) = &H5A, Exe(r, at), Tiff(r, at))
            Case &H66 : c = Flac(r, at)
            Case &H4F : c = Ogg(r, at)
            Case &H37 : c = Done(32 + I64(b, 12) + I64(b, 20), "7z", True)
                If I64(b, 12) < 0 OrElse I64(b, 20) <= 0 OrElse I64(b, 20) > (1L << 30) Then c = Nothing
            Case &H53 : c = Sqlite(b)
            Case &H38 : c = Psd(r, at)
            Case &HD0 : c = Ole(r, at)
            Case &H21 : c = Done(If(U16(b, 10) >= 23, I64(b, &HB8), U32(b, &HA8)), "pst", True)
            Case &H7B : c = Rtf(r, at)
            Case Else : If Has(b, 4, "ftyp") Then c = Mp4(r, at)
        End Select
        If c Is Nothing AndAlso b.Length >= 400 AndAlso b(4) = &H47 AndAlso b(196) = &H47 Then c = TransportStream(r, at, 192, 4)
        If c Is Nothing OrElse c.Size < 64 Then Return Nothing
        If at + c.Size > r.Length Then
            c.Size = r.Length - at
            c.Complete = False
        End If
        Return c
    End Function

    ' ---------- pictures ----------

    Private Function Jpeg(r As Reader, at As Long) As Carved
        Dim p = at + 2, taken As Date? = Nothing, picture = False
        While True
            Dim h = r.Take(p, 4)
            If h.Length < 4 OrElse h(0) <> &HFF Then Return If(picture, Done(p - at, "jpg", False), Nothing)
            If h(1) = &HFF Then
                p += 1
                Continue While
            End If
            Dim n = B16(h, 2)
            Select Case h(1)
                Case &HD9 : Return If(picture, New Carved With {.Size = p + 2 - at, .Ext = "jpg", .Complete = True, .Taken = taken}, Nothing)
                Case &HE1
                    If taken Is Nothing Then taken = ExifDate(r.Take(p + 4, n - 2))
                Case &HC0, &HC1, &HC2
                    Dim s = r.Take(p + 4, 6)
                    If s.Length < 6 OrElse (s(0) <> 8 AndAlso s(0) <> 12) OrElse B16(s, 1) = 0 OrElse B16(s, 3) = 0 OrElse s(5) > 4 Then Return Nothing
                Case &HC4, &HDB, &HDD, &HE0, &HE2 To &HEF, &HFE, &HC3, &HC5 To &HCF
                Case &HDA
                    picture = True
                    p += 2 + n
                    ' the picture data: FF is followed by 00 or a restart marker, until the next real marker
                    While True
                        p = r.Find(p, at + (1L << 30), &HFF)
                        If p < 0 Then Return Nothing
                        Dim m = r.At(p + 1)
                        If m = 0 OrElse (m >= &HD0 AndAlso m <= &HD7) Then
                            p += 2
                        ElseIf m = &HFF Then
                            p += 1
                        ElseIf m = &HD9 OrElse m = &HC4 OrElse m = &HDA OrElse m = &HDB OrElse m = &HDD OrElse m = &HFE OrElse (m >= &HE0 AndAlso m <= &HEF) Then
                            Exit While
                        Else
                            ' not possible inside a photo: from here on the place belongs to something else
                            Return New Carved With {.Size = p - at, .Ext = "jpg", .Complete = False, .Taken = taken}
                        End If
                    End While
                    Continue While
                Case Else : Return Nothing
            End Select
            If n < 2 Then Return Nothing
            p += 2 + n
        End While
        Return Nothing
    End Function

    ''' <summary>The date a photo was taken, from its EXIF part.</summary>
    Public Function ExifDate(b As Byte()) As Date?
        If b.Length < 20 OrElse Not Has(b, 0, "Exif") Then Return Nothing
        Dim big = Has(b, 6, "MM"), at = 6 + CInt(If(big, B32(b, 10), U32(b, 10))), sub_ = 0, best = ""
        For pass = 0 To 1
            If at < 6 OrElse at + 2 > b.Length Then Exit For
            Dim n = If(big, B16(b, at), U16(b, at))
            For i = 0 To Math.Min(n, 200) - 1
                Dim e = at + 2 + i * 12, tag = If(big, B16(b, e), U16(b, e)), value = CInt((If(big, B32(b, e + 8), U32(b, e + 8))) And &H7FFFFFFF)
                If tag = &H8769 Then sub_ = 6 + value
                If (tag = &H9003 OrElse (tag = &H132 AndAlso best = "")) AndAlso 6 + value + 19 <= b.Length Then best = Ascii(b, 6 + value, 19)
            Next
            at = sub_
        Next
        Dim d As Date
        If Date.TryParseExact(best, "yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, d) AndAlso d.Year >= 1990 Then Return d
        Return Nothing
    End Function

    Private Function Png(r As Reader, at As Long) As Carved
        Dim p = at + 8, first = True, before = p
        While True
            Dim h = r.Take(p, 8)
            If h.Length < 8 Then Return Nothing
            Dim n = B32(h, 0)
            For i = 4 To 7
                If Not ((h(i) >= 65 AndAlso h(i) <= 90) OrElse (h(i) >= 97 AndAlso h(i) <= 122)) Then
                    ' a damaged piece can claim any length: a huge one that leads nowhere is not believed
                    Return If(first, Nothing, Done(If(p - before > 50000000, before + 50000000, p) - at, "png", False))
                End If
            Next
            If first AndAlso Not Has(h, 4, "IHDR") Then Return Nothing
            If n > &H7FFFFFFF Then Return Nothing
            first = False
            before = p
            p += 12 + n
            If Has(h, 4, "IEND") Then Return Done(p - at, "png", True)
        End While
        Return Nothing
    End Function

    Private Function Gif(r As Reader, at As Long) As Carved
        Dim h = r.Take(at, 13)
        If h.Length < 13 OrElse (Not Has(h, 0, "GIF87a") AndAlso Not Has(h, 0, "GIF89a")) Then Return Nothing
        Dim p = at + 13, any = False
        If (h(10) And 128) <> 0 Then p += 3 * (2 << (h(10) And 7))
        While True
            Select Case r.At(p)
                Case &H3B : Return If(any, Done(p + 1 - at, "gif", True), Nothing)
                Case &H21 : p += 2
                Case &H2C
                    Dim f = r.At(p + 9)
                    p += 10
                    If (f And 128) <> 0 Then p += 3 * (2 << (f And 7))
                    p += 1
                    any = True
                Case Else : Return If(any, Done(p - at, "gif", False), Nothing)
            End Select
            While True
                Dim n = r.At(p)
                If n < 0 Then Return Nothing
                p += 1 + n
                If n = 0 Then Exit While
            End While
        End While
        Return Nothing
    End Function

    Private Function Bmp(b As Byte()) As Carved
        Dim size = U32(b, 2), pixels = U32(b, 10), head = U32(b, 14)
        If size < 64 OrElse size > (1L << 29) OrElse pixels < 26 OrElse pixels >= size OrElse Not {12L, 40L, 52L, 56L, 64L, 108L, 124L}.Contains(head) OrElse (head >= 40 AndAlso U16(b, 26) <> 1) Then Return Nothing
        Return Done(size, "bmp", True)
    End Function

    Private Function Psd(r As Reader, at As Long) As Carved
        Dim h = r.Take(at, 26)
        If h.Length < 26 OrElse (B16(h, 4) <> 1 AndAlso B16(h, 4) <> 2) OrElse Not IsZero(h.AsSpan(6, 6).ToArray()) Then Return Nothing
        Dim big = B16(h, 4) = 2, channels = B16(h, 12), rows = B32(h, 14), columns = B32(h, 18), depth = B16(h, 22), p = at + 26
        If channels < 1 OrElse channels > 56 OrElse rows < 1 OrElse rows > 300000 OrElse columns < 1 OrElse columns > 300000 Then Return Nothing
        For i = 1 To 3
            Dim wide = big AndAlso i = 3, n = r.Take(p, If(wide, 8, 4))
            If n.Length = 0 Then Return Nothing
            p += n.Length + If(wide, B64(n, 0), B32(n, 0))
        Next
        Dim packing = r.Take(p, 2)
        If packing.Length < 2 Then Return Nothing
        If B16(packing, 0) = 0 Then Return Done(p + 2 + channels * rows * ((columns * depth + 7) \ 8) - at, "psd", True)
        If B16(packing, 0) <> 1 Then Return Nothing
        Dim each_ = If(big, 4, 2), counts = r.Take(p + 2, CInt(channels * rows * each_)), sum = 0L
        For i = 0 To counts.Length - each_ Step each_
            sum += If(big, B32(counts, i), B16(counts, i))
        Next
        Return If(counts.Length = 0, Nothing, Done(p + 2 + counts.Length + sum - at, "psd", True))
    End Function

    ''' <summary>TIFF and the raw photos that are built like it: the end is the last thing any of its lists points to.</summary>
    Private Function Tiff(r As Reader, at As Long) As Carved
        Dim h = r.Take(at, 16)
        If h.Length < 16 Then Return Nothing
        Dim big = h(0) = &H4D, sizes = {0, 1, 1, 2, 4, 8, 1, 1, 2, 4, 8, 4, 8, 4}, ends = 8L, ext = "tif", taken As Date? = Nothing
        Dim n16 = Function(b As Byte(), i As Integer) If(big, B16(b, i), U16(b, i))
        Dim n32 = Function(b As Byte(), i As Integer) If(big, B32(b, i), U32(b, i))
        If h(2) = &H55 Then ext = "rw2"
        If Has(h, 8, "CR") Then ext = "cr2"
        Dim todo As New Queue(Of Long), seen As New HashSet(Of Long), good = 0
        todo.Enqueue(n32(h, 4))
        While todo.Count > 0 AndAlso seen.Count < 64
            Dim d = todo.Dequeue()
            If d < 8 OrElse d > (1L << 31) OrElse Not seen.Add(d) Then Continue While
            Dim c = r.Take(at + d, 2)
            If c.Length < 2 Then Continue While
            Dim n = n16(c, 0)
            If n = 0 OrElse n > 1000 Then Continue While
            Dim t = r.Take(at + d + 2, n * 12 + 4)
            If t.Length = 0 Then Continue While
            ends = Math.Max(ends, d + 2 + n * 12 + 4)
            Dim offsets As Long() = Nothing, counts As Long() = Nothing, jpegAt = 0L, jpegSize = 0L, valid = 0
            For i = 0 To n - 1
                Dim tag = n16(t, i * 12), type = n16(t, i * 12 + 2), count = n32(t, i * 12 + 4)
                If type < 1 OrElse type > 13 OrElse count > (1L << 28) Then Continue For
                valid += 1
                Dim bytes = count * sizes(type), value = n32(t, i * 12 + 8)
                If bytes > 4 Then ends = Math.Max(ends, value + bytes)
                Select Case tag
                    Case &H111, &H117, &H144, &H145, &H14A, &H8769
                        Dim list(CInt(Math.Min(count, 200000)) - 1) As Long
                        If list.Length = 0 Then Continue For
                        Dim raw = If(bytes > 4, r.Take(at + value, list.Length * sizes(type)), t.AsSpan(i * 12 + 8, 4).ToArray())
                        If raw.Length = 0 Then Continue For
                        For k = 0 To list.Length - 1
                            list(k) = If(sizes(type) = 2, n16(raw, k * 2), n32(raw, k * 4))
                        Next
                        If tag = &H111 OrElse tag = &H144 Then offsets = list
                        If tag = &H117 OrElse tag = &H145 Then counts = list
                        If tag = &H14A OrElse tag = &H8769 Then Array.ForEach(list, Sub(x) todo.Enqueue(x))
                    Case &H201 : jpegAt = value
                    Case &H202 : jpegSize = value
                    Case &HC612 : ext = "dng"
                    Case &H10F
                        If ext = "tif" AndAlso bytes > 4 AndAlso bytes < 100 Then
                            Dim maker = Ascii(r.Take(at + value, CInt(bytes)), 0, CInt(bytes)).ToUpperInvariant()
                            ext = If(maker.StartsWith("NIKON"), "nef", If(maker.StartsWith("SONY"), "arw", If(maker.StartsWith("PENTAX"), "pef", If(maker.StartsWith("SAMSUNG"), "srw", "tif"))))
                        End If
                    Case &H132, &H9003
                        Dim when_ As Date
                        If bytes = 20 AndAlso Date.TryParseExact(Ascii(r.Take(at + value, 19), 0, 19), "yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, when_) Then taken = when_
                End Select
            Next
            If valid * 2 < n Then Continue While
            good += 1
            If offsets IsNot Nothing AndAlso counts IsNot Nothing Then
                For k = 0 To Math.Min(offsets.Length, counts.Length) - 1
                    ends = Math.Max(ends, offsets(k) + counts(k))
                Next
            End If
            If jpegAt > 0 Then ends = Math.Max(ends, jpegAt + jpegSize)
            todo.Enqueue(n32(t, n * 12))
        End While
        If good = 0 OrElse ends > (1L << 32) Then Return Nothing
        Return New Carved With {.Size = ends, .Ext = ext, .Complete = True, .Taken = taken}
    End Function

    ' ---------- film and sound ----------

    Private Function Riff(r As Reader, at As Long) As Carved
        Dim h = r.Take(at, 12), type = Ascii(h, 8, 4), size = U32(h, 4) + 8
        Dim ext = If(type = "AVI ", "avi", If(type = "WAVE", "wav", If(type = "WEBP", "webp", "")))
        If ext = "" OrElse size < 64 Then Return Nothing
        ' films over 1 GB go on in further parts
        If ext = "avi" Then
            Dim x = r.Take(at + size, 12)
            While x.Length = 12 AndAlso Has(x, 0, "RIFF") AndAlso Has(x, 8, "AVIX")
                size += U32(x, 4) + 8
                x = r.Take(at + size, 12)
            End While
        End If
        Return Done(size + If(ext = "webp", 0, size And 1), ext, True)
    End Function

    Private ReadOnly Boxes As New HashSet(Of String)({"ftyp", "moov", "mdat", "free", "skip", "wide", "pnot", "uuid", "meta", "moof", "mfra", "sidx", "styp", "udta", "PICT", "ssix", "prft", "emsg", "junk", "mpvd", "sefd", "thum", "beam", "CNTH", "inst", "idat"})

    Private Function Mp4(r As Reader, at As Long) As Carved
        Dim p = at, brand = Ascii(r.Take(at + 8, 4), 0, 4), film = False, complete = False, media = False
        Dim ext = If(brand.StartsWith("qt"), "mov", If(brand.StartsWith("M4A") OrElse brand.StartsWith("M4B"), "m4a", If(brand.StartsWith("3g"), "3gp", If(brand = "avif" OrElse brand = "avis", "avif",
                  If(brand = "crx ", "cr3", If({"heic", "heix", "hevc", "heim", "heis", "mif1", "msf1"}.Contains(brand), "heic", "mp4"))))))
        While True
            Dim h = r.Take(p, 16)
            If h.Length < 16 Then
                If r.Length - p < 8 Then Exit While
                h = r.Take(p, 8)
                If h.Length < 8 Then Exit While
            End If
            Dim type = Ascii(h, 4, 4), n = B32(h, 0)
            If Not Boxes.Contains(type) Then Exit While
            If p > at AndAlso type = "ftyp" Then Exit While      ' the next film
            If n = 1 AndAlso h.Length = 16 Then n = B64(h, 8)
            If n < 8 OrElse n > (1L << 42) Then Exit While
            If type = "moov" OrElse type = "meta" Then film = True
            If type = "mdat" Then media = True
            p += n
            If p > r.Length Then Return If(media OrElse film, Done(p - at, ext, False), Nothing)
        End While
        complete = film AndAlso (media OrElse ext = "heic" OrElse ext = "avif")
        Return If(p - at > 32 AndAlso (film OrElse media), Done(p - at, ext, complete), Nothing)
    End Function

    Private Function Vint(b As Byte(), ByRef i As Integer, keepMark As Boolean) As Long
        If i >= b.Length OrElse b(i) = 0 Then Return -1
        Dim n = 1, mask = &H80
        While (b(i) And mask) = 0
            n += 1
            mask >>= 1
        End While
        If i + n > b.Length Then Return -1
        Dim v = CLng(If(keepMark, b(i), b(i) And (mask - 1))), ones = (b(i) And (mask - 1)) = mask - 1
        For k = 1 To n - 1
            v = (v << 8) Or b(i + k)
            If b(i + k) <> 255 Then ones = False
        Next
        i += n
        Return If(ones AndAlso Not keepMark, -2, v)
    End Function

    Private Function Matroska(r As Reader, at As Long) As Carved
        Dim b = r.Take(at, 512), i = 4
        If b.Length < 512 Then Return Nothing
        Dim n = Vint(b, i, False)
        If n < 4 OrElse n > 400 Then Return Nothing
        Dim ext = If(Ascii(b, i, CInt(n)).Contains("webm"), "webm", "mkv")
        If ext = "mkv" AndAlso Not Ascii(b, i, CInt(n)).Contains("matroska") Then Return Nothing
        Dim p = at + i + n, s = r.Take(p, 16), k = 0
        If s.Length < 16 OrElse Vint(s, k, True) <> &H18538067L Then Return Nothing
        Dim size = Vint(s, k, False)
        If size > 0 Then Return Done(p + k + size - at, ext, True)
        ' recorded live, without a size: follow the parts
        p += k
        Dim any = False
        While True
            Dim h = r.Take(p, 16), q = 0
            If h.Length < 16 Then Exit While
            Dim id = Vint(h, q, True)
            If Not {&H1F43B675L, &H1C53BB6BL, &H1549A966L, &H1654AE6BL, &H114D9B74L, &H1254C367L, &H1043A770L, &H1941A469L, &HECL, &HBFL, &HE7L, &HA3L, &HA0L, &HABL, &HA7L}.Contains(id) Then Exit While
            Dim length = Vint(h, q, False)
            If length = -1 Then Exit While
            p += q + Math.Max(0, length)
            any = True
        End While
        Return If(any, Done(p - at, ext, False), Nothing)
    End Function

    Private Function Asf(r As Reader, at As Long) As Carved
        Dim p = at, objects = 0, sound = True, head = r.Take(at, 24)
        If head.Length < 24 Then Return Nothing
        Dim inside = r.Take(at, CInt(Math.Min(Math.Max(30, I64(head, 16)), 65536)))
        ' the mark of a video stream anywhere in the header
        For i = 0 To inside.Length - 16
            If HasBytes(inside, i, &HC0, &HEF, &H19, &HBC, &H4D, &H5B, &HCF, &H11) Then sound = False
        Next
        While True
            Dim h = r.Take(p, 24)
            If h.Length < 24 Then Exit While
            Dim n = I64(h, 16), known = objects = 0 OrElse HasBytes(h, 0, &H36, &H26, &HB2, &H75) OrElse HasBytes(h, 0, &H90, &H8, 0, &H33) OrElse HasBytes(h, 0, &HD3, &H29, &HE2, &HD6) OrElse HasBytes(h, 0, &HF8, &H3, &HB1, &HFE) OrElse HasBytes(h, 0, &HD0, &H3F, &HB7, &H3C)
            If Not known OrElse n < 24 OrElse n > (1L << 40) Then Exit While
            p += n
            objects += 1
        End While
        Return If(objects > 0, Done(p - at, If(sound, "wma", "wmv"), objects > 1), Nothing)
    End Function

    ''' <summary>Film from cameras and TV recordings: a mark every 188 bytes (192 with a time stamp).</summary>
    Private Function TransportStream(r As Reader, at As Long, packet As Integer, first As Integer) As Carved
        Dim p = at + first, n = 0L
        While r.At(p) = &H47
            p += packet
            n += 1
        End While
        Return If(n < 200, Nothing, Done(n * packet, If(packet = 192, "m2ts", "ts"), True))
    End Function

    Private ReadOnly Rates As Integer(,) = {{0, 32, 64, 96, 128, 160, 192, 224, 256, 288, 320, 352, 384, 416, 448}, {0, 32, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320, 384}, {0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320},
                                           {0, 32, 48, 56, 64, 80, 96, 112, 128, 144, 160, 176, 192, 224, 256}, {0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160}}

    Private Function Mp3Frame(h As Byte()) As Integer
        If h.Length < 4 OrElse h(0) <> &HFF OrElse (h(1) And &HE0) <> &HE0 Then Return 0
        Dim version = (h(1) >> 3) And 3, layer = 4 - ((h(1) >> 1) And 3), rate = h(2) >> 4, hz = (h(2) >> 2) And 3, pad = (h(2) >> 1) And 1
        If version = 1 OrElse layer = 4 OrElse rate = 0 OrElse rate = 15 OrElse hz = 3 Then Return 0
        Dim kbps = Rates(If(version = 3, layer - 1, If(layer = 1, 3, 4)), rate), frequency = {44100, 48000, 32000}(hz) >> If(version = 3, 0, If(version = 2, 1, 2))
        If layer = 1 Then Return (12000 * kbps \ frequency + pad) * 4
        Return If(layer = 3 AndAlso version <> 3, 72000, 144000) * kbps \ frequency + pad
    End Function

    Private Function Mp3(r As Reader, at As Long, tag As Long) As Carved
        Dim p = at + tag, frames = 0
        ' some programs leave zeros between the tag and the sound
        If tag > 0 Then
            Dim guard_ = 0
            While r.At(p) = 0 AndAlso guard_ < 65536
                p += 1
                guard_ += 1
            End While
            If Has(r.Take(p, 4), 0, "fLaC") Then
                Dim c = Flac(r, p)
                If c IsNot Nothing Then c.Size += p - at
                Return c
            End If
        End If
        While True
            Dim n = Mp3Frame(r.Take(p, 4))
            If n = 0 Then Exit While
            p += n
            frames += 1
        End While
        If frames < If(tag > 0, 4, 40) Then Return Nothing
        If Has(r.Take(p, 3), 0, "TAG") Then p += 128
        Return Done(p - at, "mp3", True)
    End Function

    Private ReadOnly Crc8 As Byte() = MakeCrc8()
    Private Function MakeCrc8() As Byte()
        Dim t(255) As Byte
        For i = 0 To 255
            Dim c = i
            For k = 1 To 8
                c = If((c And 128) <> 0, (c << 1) Xor 7, c << 1) And 255
            Next
            t(i) = CByte(c)
        Next
        Return t
    End Function

    ''' <summary>The length of a FLAC frame header with a right check value, or 0.</summary>
    Private Function FlacHead(h As Byte()) As Integer
        If h.Length < 16 OrElse h(0) <> &HFF OrElse (h(1) And &HFE) <> &HF8 Then Return 0
        Dim n = 4, lead = h(4)
        If lead < 128 Then n += 1 Else n += If(lead >= &HFE, 7, If(lead >= &HFC, 6, If(lead >= &HF8, 5, If(lead >= &HF0, 4, If(lead >= &HE0, 3, 2)))))
        Dim block = h(2) >> 4, hz = h(2) And 15
        n += If(block = 6, 1, If(block = 7, 2, 0)) + If(hz = 12, 1, If(hz = 13 OrElse hz = 14, 2, 0))
        If n >= h.Length Then Return 0
        Dim c = 0
        For i = 0 To n - 1
            c = Crc8(c Xor h(i))
        Next
        Return If(c = h(n), n + 1, 0)
    End Function

    Private Function Flac(r As Reader, at As Long) As Carved
        Dim p = at + 4, last = False, largest = 0L
        While Not last
            Dim h = r.Take(p, 4)
            If h.Length < 4 OrElse (h(0) And 127) > 6 Then Return Nothing
            last = (h(0) And 128) <> 0
            If (h(0) And 127) = 0 Then largest = B32(r.Take(p + 10, 4), 0) And &HFFFFFF
            p += 4 + (B32(h, 0) And &HFFFFFF)
        End While
        If FlacHead(r.Take(p, 16)) = 0 Then Return Nothing
        If largest = 0 Then largest = 65536
        Dim frame = p
        While True
            Dim q = frame + 10, found = -1L
            While True
                q = r.Find(q, frame + largest + 1, &HFF)
                If q < 0 Then Exit While
                If FlacHead(r.Take(q, 16)) > 0 Then
                    found = q
                    Exit While
                End If
                q += 1
            End While
            If found < 0 Then Exit While
            frame = found
        End While
        ' the last frame ends with a check value over the whole frame
        Dim b = r.Take(frame, CInt(Math.Min(Math.Min(largest, 1048576) + 512, r.Length - frame))), c16 = 0, ends = 0
        For i = 0 To b.Length - 3
            c16 = c16 Xor (CInt(b(i)) << 8)
            For k = 1 To 8
                c16 = If((c16 And &H8000) <> 0, (c16 << 1) Xor &H8005, c16 << 1) And &HFFFF
            Next
            If i > 8 AndAlso b(i + 1) = c16 >> 8 AndAlso b(i + 2) = (c16 And 255) Then
                ' by chance it can fit too early: the real end is followed by the zeros that fill up the sector
                Dim rest = CInt((512 - ((frame + i + 3 - at) And 511)) And 511)
                If ends = 0 Then ends = i + 3
                If i + 3 + rest <= b.Length AndAlso IsZero(b.AsSpan(i + 3, rest).ToArray()) Then
                    ends = i + 3
                    Exit For
                End If
            End If
        Next
        Return Done(frame + If(ends = 0, largest, ends) - at, "flac", ends > 0)
    End Function

    Private Function Ogg(r As Reader, at As Long) As Carved
        Dim p = at, pages = 0, first = r.Take(at, 80), open_ As New HashSet(Of Long)
        While True
            Dim h = r.Take(p, 27)
            If h.Length < 27 OrElse Not Has(h, 0, "OggS") OrElse h(4) <> 0 Then Exit While
            Dim serial = U32(h, 14), list = r.Take(p + 27, h(26)), size = 27L + h(26)
            For Each s In list
                size += s
            Next
            If (h(5) And 2) <> 0 Then
                If pages > 0 AndAlso open_.Count = 0 Then Exit While      ' the next song
                open_.Add(serial)
            End If
            If (h(5) And 4) <> 0 Then open_.Remove(serial)
            p += size
            pages += 1
        End While
        Return If(pages < 3, Nothing, Done(p - at, If(Ascii(first, 0, first.Length).Contains("OpusHead"), "opus", "ogg"), open_.Count = 0))
    End Function

    ' ---------- documents and archives ----------

    Private Function FindText(r As Reader, from As Long, limit As Long, text As String) As Long
        Dim p = from
        While True
            p = r.Find(p, limit, CByte(AscW(text(0))))
            If p < 0 Then Return -1
            If Has(r.Take(p, text.Length), 0, text) Then Return p
            p += 1
        End While
        Return -1
    End Function

    Private Function Pdf(r As Reader, at As Long) As Carved
        Dim limit = Math.Min(r.Length, at + (1L << 28)), p = at + 8, ends = -1L
        Dim head = Ascii(r.Take(at, CInt(Math.Min(1024, r.Length - at))), 0, CInt(Math.Min(1024, r.Length - at)))
        ' "fast web view" files say how long they are
        Dim fast = Text.RegularExpressions.Regex.Match(head, "/Linearized.{0,200}?/L\s+(\d{1,10})\b", Text.RegularExpressions.RegexOptions.Singleline)
        If fast.Success Then
            Dim size = Long.Parse(fast.Groups(1).Value), tail = r.Take(at + size - 32, 32)
            If size > 100 AndAlso Ascii(tail, 0, tail.Length).Contains("%%EOF") Then
                Return Done(size, "pdf", True)
            End If
        End If
        While True
            Dim e = FindText(r, p, limit, "%%EOF")
            If e < 0 Then Exit While
            Dim next_ = FindText(r, p, e, "%PDF-1")
            If next_ > 0 AndAlso (next_ - at) Mod 512 = 0 AndAlso ends > 0 Then Exit While      ' already in the next document
            ends = e + 5
            While r.At(ends) = 13 OrElse r.At(ends) = 10
                ends += 1
            End While
            ' was the document saved again with changes behind the old end? They start with "12 0 obj" or "xref"
            Dim after = r.Take(ends, 24)
            If Not Text.RegularExpressions.Regex.IsMatch(Ascii(after, 0, after.Length), "^\s*(\d+\s+\d+\s+obj|xref|%)") Then Exit While
            p = ends
        End While
        Return If(ends < 0, Nothing, Done(ends - at, "pdf", True))
    End Function

    Private Function Zip(r As Reader, at As Long) As Carved
        Dim p = at, ext = "zip", entries = 0, names As New List(Of String)
        While True
            Dim h = r.Take(p, 30)
            If h.Length < 30 Then h = r.Take(p, 22)
            If h.Length < 22 OrElse Not Has(h, 0, "PK") Then Return If(entries > 0, Done(p - at, ZipKind(names, ext), False), Nothing)
            Select Case B16(h, 2)
                Case &H304
                    Dim flags = U16(h, 6), packed = U32(h, 18), nameLength = U16(h, 26), extra = U16(h, 28)
                    If U16(h, 4) > 100 OrElse nameLength = 0 OrElse nameLength > 1024 Then Return Nothing
                    Dim name_ = Ascii(r.Take(p + 30, nameLength), 0, nameLength)
                    names.Add(name_)
                    If name_ = "mimetype" AndAlso packed > 0 AndAlso packed < 100 Then
                        Dim type = Ascii(r.Take(p + 30 + nameLength + extra, CInt(packed)), 0, CInt(packed))
                        ext = If(type.Contains("epub"), "epub", If(type.Contains("opendocument.text"), "odt", If(type.Contains("spreadsheet"), "ods", If(type.Contains("presentation"), "odp", ext))))
                    End If
                    If packed = &HFFFFFFFFL Then
                        Dim x = r.Take(p + 30 + nameLength, extra), i = 0
                        While i + 4 <= x.Length
                            If U16(x, i) = 1 Then packed = I64(x, i + If(U16(x, i + 2) >= 16, 12, 4))
                            i += 4 + U16(x, i + 2)
                        End While
                    End If
                    If packed < 0 OrElse packed > (1L << 42) Then Return Nothing
                    p += 30 + nameLength + extra
                    entries += 1
                    If (flags And 8) <> 0 AndAlso packed = 0 Then
                        ' the size comes after the data: look for the next mark, and check it against the distance
                        Dim q = p, hit = -1L
                        While True
                            q = FindText(r, q, Math.Min(r.Length, p + (1L << 28)), "PK")
                            If q < 0 Then Return Nothing
                            Dim m = r.Take(q, 24)
                            If m.Length < 16 Then Return Nothing
                            If B16(m, 2) = &H708 AndAlso (U32(m, 8) = q - p OrElse I64(m, 8) = q - p) Then
                                hit = q + If(I64(m, 8) = q - p AndAlso m.Length = 24 AndAlso Has(m, 16, "PK") = False, 24, 16)
                                Exit While
                            End If
                            q += 2
                        End While
                        p = hit
                    Else
                        p += packed
                    End If
                Case &H102
                    If entries = 0 OrElse h.Length < 30 Then Return Nothing
                    p += 46 + U16(h, 28) + U16(r.Take(p + 30, 4), 0) + U16(r.Take(p + 30, 4), 2)
                Case &H606
                    If I64(h, 4) < 44 OrElse I64(h, 4) > 1048576 Then Return Nothing
                    p += 12 + I64(h, 4)
                Case &H607 : p += 20
                Case &H506 : Return If(entries = 0, Nothing, Done(p + 22 + U16(h, 20) - at, ZipKind(names, ext), True))
                Case Else : Return If(entries > 0, Done(p - at, ZipKind(names, ext), False), Nothing)
            End Select
        End While
        Return Nothing
    End Function

    Private Function ZipKind(names As List(Of String), ext As String) As String
        If ext <> "zip" Then Return ext
        If names.Any(Function(n) n.StartsWith("word/")) Then Return "docx"
        If names.Any(Function(n) n.StartsWith("xl/")) Then Return "xlsx"
        If names.Any(Function(n) n.StartsWith("ppt/")) Then Return "pptx"
        If names.Contains("AndroidManifest.xml") Then Return "apk"
        If names.Contains("META-INF/MANIFEST.MF") Then Return "jar"
        Return "zip"
    End Function

    Private Function Rar(r As Reader, at As Long) As Carved
        Dim h = r.Take(at, 8)
        If HasBytes(h, 0, &H52, &H61, &H72, &H21, &H1A, &H7, 1, 0) Then
            Dim p = at + 8, blocks = 0
            While True
                Dim b = r.Take(p, CInt(Math.Min(64, r.Length - p))), i = 4
                If b.Length < 7 Then Exit While
                Dim size = Var(b, i), start = i, type = Var(b, i), flags = Var(b, i), data = 0L
                If size <= 0 OrElse size > 2097152 OrElse type < 1 OrElse type > 5 Then Exit While
                If (flags And 1) <> 0 Then Var(b, i)
                If (flags And 2) <> 0 Then data = Var(b, i)
                If data < 0 Then Exit While
                p += start + size + data
                blocks += 1
                If type = 5 Then Return Done(p - at, "rar", True)
            End While
            Return If(blocks > 1, Done(p - at, "rar", False), Nothing)
        End If
        If Not HasBytes(h, 0, &H52, &H61, &H72, &H21, &H1A, &H7, 0) Then Return Nothing
        Dim q = at + 7, n = 0
        While True
            Dim b = r.Take(q, 11)
            If b.Length < 11 Then b = r.Take(q, 7)
            If b.Length < 7 Then Exit While
            Dim type = b(2), flags = U16(b, 3), size = CLng(U16(b, 5))
            If type < &H72 OrElse type > &H7B OrElse size < 7 Then Exit While
            If (flags And &H8000) <> 0 OrElse type = &H74 Then size += U32(b, 7)
            If type = &H74 AndAlso (flags And &H100) <> 0 Then size += U32(r.Take(q + 32, 4), 0) << 32
            q += size
            n += 1
            If type = &H7B Then Return Done(q - at, "rar", True)
        End While
        Return If(n > 1, Done(q - at, "rar", False), Nothing)
    End Function

    Private Function Var(b As Byte(), ByRef i As Integer) As Long
        Dim v = 0L, shift = 0
        While i < b.Length AndAlso shift < 63
            v = v Or (CLng(b(i) And 127) << shift)
            i += 1
            If (b(i - 1) And 128) = 0 Then Return v
            shift += 7
        End While
        Return -1
    End Function

    Private Function Sqlite(b As Byte()) As Carved
        Dim page = B16(b, 16), pages = B32(b, 28)
        If page = 1 Then page = 65536
        If page < 512 OrElse (page And (page - 1)) <> 0 OrElse pages = 0 OrElse b(21) <> 64 OrElse b(22) <> 32 Then Return Nothing
        Return Done(pages * page, "sqlite", True)
    End Function

    ''' <summary>Old Office files (doc, xls, ppt, msg): a small file system of their own.</summary>
    Private Function Ole(r As Reader, at As Long) As Carved
        Dim h = r.Take(at, 512), shift = U16(h, 30)
        If h.Length < 512 OrElse (shift <> 9 AndAlso shift <> 12) OrElse U16(h, 28) <> &HFFFE Then Return Nothing
        Dim sector = 1 << shift, tables = U32(h, 44), highest = 0L, seen = 0L
        If tables = 0 OrElse tables > 100000 Then Return Nothing
        Dim places As New List(Of Long)
        For i = 0 To 108
            Dim s = U32(h, 76 + i * 4)
            If s < &HFFFFFFF0L Then places.Add(s)
        Next
        Dim more = U32(h, 68), guard_ = 0
        While more < &HFFFFFFF0L AndAlso guard_ < 1000 AndAlso places.Count < tables
            Dim d = r.Take(at + (more + 1) * sector, sector)
            If d.Length = 0 Then Exit While
            For i = 0 To sector \ 4 - 2
                If U32(d, i * 4) < &HFFFFFFF0L Then places.Add(U32(d, i * 4))
            Next
            more = U32(d, sector - 4)
            guard_ += 1
        End While
        For Each s In places
            Dim t = r.Take(at + (s + 1) * sector, sector)
            If t.Length = 0 Then Return Nothing
            For i = 0 To sector \ 4 - 1
                If U32(t, i * 4) <> &HFFFFFFFFL Then highest = Math.Max(highest, seen + i)
            Next
            seen += sector \ 4
        Next
        If highest = 0 Then Return Nothing
        Dim size = (highest + 2) * sector, folder = r.Take(at + (U32(h, 48) + 1) * sector, sector), ext = "doc"
        Dim names = New Text.StringBuilder(), next_ = U32(h, 48)
        For i = 0 To 3
            If folder.Length = 0 Then Exit For
            names.Append(Text.Encoding.Unicode.GetString(folder))
            folder = r.Take(at + (next_ + 2 + i) * sector, sector)
        Next
        Dim n = names.ToString()
        If Not n.Contains("Root Entry") AndAlso Not n.Contains("R" & vbNullChar) Then Return Nothing
        ext = If(n.Contains("WordDocument"), "doc", If(n.Contains("Workbook") OrElse n.Contains("Book" & vbNullChar), "xls", If(n.Contains("PowerPoint"), "ppt", If(n.Contains("__properties"), "msg", If(n.Contains("VisioDocument"), "vsd", If(n.Contains("Catalog"), "db", "msi"))))))
        Return Done(size, ext, True)
    End Function

    Private Function Rtf(r As Reader, at As Long) As Carved
        Dim depth = 0, p = at
        While p < at + (1L << 28)
            Select Case r.At(p)
                Case -1, 0 : Return Nothing
                Case 92 : p += 1
                Case 123 : depth += 1
                Case 125
                    depth -= 1
                    If depth = 0 Then Return Done(p + 1 - at, "rtf", True)
            End Select
            p += 1
        End While
        Return Nothing
    End Function

    Private Function Exe(r As Reader, at As Long) As Carved
        Dim h = r.Take(at, 64), pe = at + U32(h, 60)
        Dim c = r.Take(pe, 24)
        If h.Length < 64 OrElse U32(h, 60) > 4096 OrElse c.Length < 24 OrElse Not HasBytes(c, 0, &H50, &H45, 0, 0) Then Return Nothing
        Dim sections = U16(c, 6), optional_ = U16(c, 20), t = r.Take(pe + 24 + optional_, sections * 40), ends = 0L
        If sections = 0 OrElse sections > 96 OrElse t.Length = 0 Then Return Nothing
        For i = 0 To sections - 1
            ends = Math.Max(ends, U32(t, i * 40 + 20) + U32(t, i * 40 + 16))
        Next
        ' the signature lies behind the last section
        Dim o = r.Take(pe + 24, optional_), at_ = If(U16(o, 0) = &H20B, 144, 128)
        If U32(o, at_) >= ends AndAlso U32(o, at_ + 4) < 1048576 Then ends = U32(o, at_) + U32(o, at_ + 4)
        Return Done(ends, If((U16(c, 22) And &H2000) <> 0, "dll", "exe"), True)
    End Function
End Module
