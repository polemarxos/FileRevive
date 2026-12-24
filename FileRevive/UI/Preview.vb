Imports System.Collections.Generic
Imports System.Drawing
Imports System.Drawing.Imaging
Imports System.IO
Imports System.IO.Compression
Imports System.Linq
Imports System.Runtime.InteropServices
Imports System.Threading
Imports System.Threading.Tasks
Imports System.Windows.Forms
Imports SkiaSharp

Friend Class PreviewData
    Public Property Picture As Bitmap
    Public Property Text As String = ""
    ''' <summary>A short remark, for example that a part is missing.</summary>
    Public Property Note As String = ""
    Public Property IsVideo As Boolean
    Public Property Wav As Byte()
    Public Property Length As TimeSpan
End Class

''' <summary>Reads a found file straight from the disk and makes something to look at. Runs in the background.</summary>
Friend Module PreviewLoader
    Private Const Largest As Integer = 1600
    ''' <summary>For the self-test.</summary>
    Friend LastProblem As String = ""
    Private ReadOnly Told As New HashSet(Of String)
    Private ReadOnly Pictures As New HashSet(Of String)({"jpg", "jpeg", "jfif", "png", "gif", "bmp", "webp", "ico", "wbmp"})
    Private ReadOnly RawPhotos As New HashSet(Of String)({"cr2", "cr3", "nef", "arw", "dng", "orf", "rw2", "raf", "pef", "srw", "psd"})
    Private ReadOnly Office As New Dictionary(Of String, String()) From {
        {"docx", {"word/document.xml"}}, {"docm", {"word/document.xml"}}, {"xlsx", {"xl/sharedStrings.xml", "xl/worksheets/sheet1.xml"}}, {"xlsm", {"xl/sharedStrings.xml"}},
        {"pptx", {"ppt/slides/slide1.xml", "ppt/slides/slide2.xml"}}, {"odt", {"content.xml"}}, {"ods", {"content.xml"}}, {"odp", {"content.xml"}}}

    Public Function Load(f As FoundFile) As PreviewData
        If f.State = State.Lost Then Return New PreviewData With {.Note = Tr("Nothing is left to show.")}
        If f.Size = 0 Then Return New PreviewData With {.Note = Tr("The file is empty.")}
        If f.Encrypted Then Return New PreviewData()
        Dim shown As PreviewData = Nothing, media = True
        Try
            If f.Ext = "svg" Then
                shown = Svg(f)
            ElseIf Pictures.Contains(f.Ext) Then
                ' a found picture can claim a size far beyond its real end; its beginning is enough to show it
                Dim part = f.Size > 100000000
                shown = Picture(If(part, f.Head(100000000), All(f)))
                If part AndAlso shown IsNot Nothing AndAlso shown.Note <> "" Then shown.Note = Tr("Very large file: only its first part is shown.")
            ElseIf RawPhotos.Contains(f.Ext) Then
                shown = Embedded(f)
                If shown Is Nothing Then shown = ByWindows(f)
            ElseIf f.Kind = Kind.Photo AndAlso f.Ext <> "ai" Then
                shown = If(f.Ext.StartsWith("tif"), Gdi(f), ByWindows(f))
            ElseIf f.Kind = Kind.Video Then
                shown = Film(f)
            ElseIf f.Kind = Kind.Sound AndAlso f.Ext <> "mid" Then
                shown = Sound(f)
            ElseIf f.Ext = "pdf" Then
                shown = Pdf(f)
            ElseIf Office.ContainsKey(f.Ext) Then
                shown = If(Words_(f), Entries(f))
            ElseIf {"zip", "jar", "apk", "epub"}.Contains(f.Ext) Then
                shown = Entries(f)
            Else
                media = False
            End If
        Catch ex As Exception When Not TypeOf ex Is OutOfMemoryException OrElse f.Size > 50000000
            ' damaged contents fail in as many ways as there are formats
            LastProblem = f.Ext & ": " & ex.GetType().Name & " " & ex.Message
            ' the kind of file only, never its name, and each problem once
            SyncLock Told
                If Told.Count < 50 AndAlso Told.Add(LastProblem) Then Log.Write("No preview for " & LastProblem)
            End SyncLock
        End Try
        If shown IsNot Nothing Then
            If shown.Note = "" AndAlso f.State = State.Partial_ Then shown.Note = Tr("Parts of it may be wrong or missing.")
            Return shown
        End If
        Dim plain = Start(f)
        If media Then plain.Note = If(f.State = State.Partial_ OrElse f.Kind = Kind.Photo AndAlso Pictures.Contains(f.Ext), Tr("Too damaged to show. These are its first bytes:"), Tr("Windows cannot show this one: it is damaged, or a codec is missing. These are its first bytes:"))
        Return plain
    End Function

    Private Function All(f As FoundFile) As Byte()
        If f.Size > 250000000 Then Throw New InvalidDataException("too large")
        Return f.Head(CInt(f.Size))
    End Function

    ''' <summary>Shows also the part of a picture that is left when the rest is gone.</summary>
    Private Function Picture(b As Byte()) As PreviewData
        Using data = SKData.CreateCopy(b), codec = SKCodec.Create(data)
            If codec Is Nothing Then Return Nothing
            Dim k = Math.Min(1.0F, Largest / CSng(Math.Max(codec.Info.Width, codec.Info.Height))), size = codec.GetScaledDimensions(k)
            If CLng(size.Width) * size.Height > 200000000 Then Return Nothing
            Dim info As New SKImageInfo(size.Width, size.Height, SKColorType.Bgra8888, SKAlphaType.Premul)
            Using full As New SKBitmap(info)
                full.Erase(SKColors.Transparent)
                Dim result = codec.GetPixels(info, full.GetPixels())
                If result <> SKCodecResult.Success AndAlso result <> SKCodecResult.IncompleteInput AndAlso result <> SKCodecResult.ErrorInInput Then Return Nothing
                Dim out = ToGdi(full)
                Select Case codec.EncodedOrigin
                    Case SKEncodedOrigin.BottomRight : out.RotateFlip(RotateFlipType.Rotate180FlipNone)
                    Case SKEncodedOrigin.RightTop : out.RotateFlip(RotateFlipType.Rotate90FlipNone)
                    Case SKEncodedOrigin.LeftBottom : out.RotateFlip(RotateFlipType.Rotate270FlipNone)
                End Select
                Return New PreviewData With {.Picture = out, .Text = "", .Note = If(result = SKCodecResult.Success, "", Tr("A part of the picture is missing.")) }
            End Using
        End Using
    End Function

    Private Function ToGdi(b As SKBitmap) As Bitmap
        Dim k = Math.Min(1.0, Largest / Math.Max(b.Width, b.Height))
        Using full As New Bitmap(b.Width, b.Height, b.RowBytes, PixelFormat.Format32bppPArgb, b.GetPixels())
            Return New Bitmap(full, New Size(Math.Max(1, CInt(b.Width * k)), Math.Max(1, CInt(b.Height * k))))
        End Using
    End Function

    Private Function Gdi(f As FoundFile) As PreviewData
        Using m As New MemoryStream(All(f)), i = Image.FromStream(m)
            Dim k = Math.Min(1.0, Largest / Math.Max(i.Width, i.Height))
            Return New PreviewData With {.Picture = New Bitmap(i, New Size(Math.Max(1, CInt(i.Width * k)), Math.Max(1, CInt(i.Height * k))))}
        End Using
    End Function

    Private Function Svg(f As FoundFile) As PreviewData
        If f.Size > 20000000 Then Return Nothing
        Dim b = All(f), text_ = System.Text.Encoding.UTF8.GetString(b)
        ' a drawing may point to other files or to the internet: only what is inside it is shown
        text_ = System.Text.RegularExpressions.Regex.Replace(text_, "(href\s*=\s*)([""'])(?!#|data:)[^""']*\2", "$1$2$2")
        Using s As New Global.Svg.Skia.SKSvg()
            Dim p = s.FromSvg(text_)
            If p Is Nothing OrElse p.CullRect.Width < 1 OrElse p.CullRect.Height < 1 Then Return Nothing
            Dim k = 800 / Math.Max(p.CullRect.Width, p.CullRect.Height)
            Using full As New SKBitmap(Math.Max(1, CInt(p.CullRect.Width * k)), Math.Max(1, CInt(p.CullRect.Height * k)), SKColorType.Bgra8888, SKAlphaType.Premul), c As New SKCanvas(full)
                c.Clear(SKColors.White)
                c.Scale(k)
                c.Translate(-p.CullRect.Left, -p.CullRect.Top)
                c.DrawPicture(p)
                c.Flush()
                Return New PreviewData With {.Picture = ToGdi(full)}
            End Using
        End Using
    End Function

    ''' <summary>Raw photos carry a finished JPEG for the screen of the camera: the largest one.</summary>
    Private Function Embedded(f As FoundFile) As PreviewData
        Dim b = f.Head(60000000), best = -1, most = 0L, i = 0, tried = 0
        While tried < 40
            i = Array.IndexOf(b, CByte(255), i)
            If i < 0 OrElse i + 4 > b.Length Then Exit While
            If b(i + 1) = &HD8 AndAlso b(i + 2) = &HFF Then
                tried += 1
                Using d = SKData.CreateCopy(b.AsSpan(i, Math.Min(b.Length - i, 20000000)).ToArray()), c = SKCodec.Create(d)
                    If c IsNot Nothing AndAlso CLng(c.Info.Width) * c.Info.Height > most Then
                        most = CLng(c.Info.Width) * c.Info.Height
                        best = i
                    End If
                End Using
            End If
            i += 1
        End While
        Return If(best < 0, Nothing, Picture(b.AsSpan(best).ToArray()))
    End Function

    ''' <summary>HEIC, AVIF and other pictures Windows has a codec for.</summary>
    Private Function ByWindows(f As FoundFile) As PreviewData
        Using s = f.Open(), ras = s.AsRandomAccessStream()
            Dim d = Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(ras).AsTask().GetAwaiter().GetResult()
            Dim k = Math.Min(1.0, Largest / Math.Max(d.PixelWidth, d.PixelHeight))
            Dim t As New Windows.Graphics.Imaging.BitmapTransform With {.ScaledWidth = CUInt(Math.Max(1, d.PixelWidth * k)), .ScaledHeight = CUInt(Math.Max(1, d.PixelHeight * k))}
            Dim pixels = d.GetPixelDataAsync(Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied, t,
                                             Windows.Graphics.Imaging.ExifOrientationMode.RespectExifOrientation, Windows.Graphics.Imaging.ColorManagementMode.DoNotColorManage).AsTask().GetAwaiter().GetResult().DetachPixelData()
            Dim turned = d.OrientedPixelWidth <> d.PixelWidth, w = CInt(If(turned, t.ScaledHeight, t.ScaledWidth)), h = CInt(If(turned, t.ScaledWidth, t.ScaledHeight))
            Dim out As New Bitmap(w, h, PixelFormat.Format32bppPArgb), l = out.LockBits(New Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb)
            Marshal.Copy(pixels, 0, l.Scan0, Math.Min(pixels.Length, l.Stride * h))
            out.UnlockBits(l)
            Return New PreviewData With {.Picture = out}
        End Using
    End Function

    Private Function Pdf(f As FoundFile) As PreviewData
        Using s = f.Open(), ras = s.AsRandomAccessStream(), target As New Windows.Storage.Streams.InMemoryRandomAccessStream()
            Dim d = Windows.Data.Pdf.PdfDocument.LoadFromStreamAsync(ras).AsTask().GetAwaiter().GetResult()
            Using page = d.GetPage(0)
                page.RenderToStreamAsync(target, New Windows.Data.Pdf.PdfPageRenderOptions With {.DestinationWidth = 1000}).AsTask().GetAwaiter().GetResult()
            End Using
            target.Seek(0)
            Using m As New MemoryStream()
                target.AsStreamForRead().CopyTo(m)
                Dim out = Picture(m.ToArray())
                If out IsNot Nothing Then out.Text = Tr("Page 1 of {0}", d.PageCount)
                Return out
            End Using
        End Using
    End Function

    Private Function Film(f As FoundFile) As PreviewData
        Using r = MediaReader.Open(f, False)
            Dim best As Bitmap = Nothing, time = TimeSpan.Zero
            ' many films begin with black
            For Each part In {0.1, 0.35, 0.0}
                If r.Duration > TimeSpan.Zero OrElse part = 0 Then
                    Try
                        If Not r.Seek(r.Duration * part) AndAlso part > 0 Then Continue For
                        Dim b = r.NextFrame(960, time, Function(t) True)
                        If b Is Nothing Then Continue For
                        best?.Dispose()
                        best = b
                        If Not IsDark(b) Then Exit For
                    Catch ex As InvalidDataException
                        LastProblem = "frame: " & ex.Message
                    End Try
                End If
            Next
            Return If(best Is Nothing, Nothing, New PreviewData With {.Picture = best, .IsVideo = True, .Length = r.Duration})
        End Using
    End Function

    Private Function IsDark(b As Bitmap) As Boolean
        For x = 1 To 9
            For y = 1 To 9
                If b.GetPixel(b.Width * x \ 10, b.Height * y \ 10).GetBrightness() > 0.12 Then Return False
            Next
        Next
        Return True
    End Function

    Private Function Sound(f As FoundFile) As PreviewData
        Using r = MediaReader.Open(f, True)
            Dim wav = r.ReadWav(60)
            Return New PreviewData With {.Wav = wav, .Length = r.Duration, .Picture = Wave(wav)}
        End Using
    End Function

    ''' <summary>The shape of the sound: silence and noise can be told from music at a glance.</summary>
    Private Function Wave(wav As Byte()) As Bitmap
        Dim b As New Bitmap(600, 160), n = (wav.Length - 44) \ 2
        Using g = Graphics.FromImage(b), p As New Pen(Theme.Accent, 2)
            For x = 0 To 199
                Dim top = 0, from = CLng(n) * x \ 200, till = CLng(n) * (x + 1) \ 200, step_ = Math.Max(1, (till - from) \ 300)
                For i = from To till - 1 Step step_
                    top = Math.Max(top, Math.Abs(CInt(BitConverter.ToInt16(wav, CInt(44 + i * 2)))))
                Next
                Dim h = Math.Max(1, top * 75 \ 32768)
                g.DrawLine(p, x * 3 + 1, 80 - h, x * 3 + 1, 80 + h)
            Next
        End Using
        Return b
    End Function

    Private Function ReadEntry(e As ZipArchiveEntry) As String
        Using s = e.Open()
            Dim b(1048575) As Byte, n = s.ReadAtLeast(b, b.Length, False)
            Return System.Text.Encoding.UTF8.GetString(b, 0, n)
        End Using
    End Function

    Private Function Words_(f As FoundFile) As PreviewData
        Using s = f.Open(), z As New ZipArchive(s, ZipArchiveMode.Read)
            Dim out As New System.Text.StringBuilder()
            For Each name_ In Office(f.Ext)
                Dim e = z.GetEntry(name_)
                If e IsNot Nothing Then out.Append(ReadEntry(e)).Append(vbLf)
            Next
            Dim t = System.Text.RegularExpressions.Regex.Replace(out.ToString(), "</(w:p|a:p|text:p|text:h|si|table:table-row)>|<w:br/>", vbLf)
            t = Net.WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Replace(t, "<[^>]*>", ""))
            t = System.Text.RegularExpressions.Regex.Replace(t, "\n\s*\n+", vbLf).Trim()
            Return If(t = "", Nothing, New PreviewData With {.Text = t.Substring(0, Math.Min(3000, t.Length))})
        End Using
    End Function

    Private Function Entries(f As FoundFile) As PreviewData
        Using s = f.Open(), z As New ZipArchive(s, ZipArchiveMode.Read)
            Dim lines = z.Entries.Where(Function(e) e.Name <> "").Take(60).Select(Function(e) e.FullName & "  " & Fmt.Bytes(e.Length))
            Return New PreviewData With {.Text = Tr("{0} files inside:", Fmt.Number(z.Entries.Where(Function(e) e.Name <> "").Count())) & vbLf & String.Join(vbLf, lines)}
        End Using
    End Function

    ''' <summary>The first lines of a text, or the first bytes of anything else.</summary>
    Private Function Start(f As FoundFile) As PreviewData
        Dim head = f.Head(3000), odd = 0
        If head.Length = 0 Then Return New PreviewData()
        Dim wide = head.Length > 4 AndAlso head(0) = 255 AndAlso head(1) = 254
        For Each b In head
            If b < 32 AndAlso b <> 9 AndAlso b <> 10 AndAlso b <> 13 Then odd += 1
        Next
        If wide Then Return New PreviewData With {.Text = System.Text.Encoding.Unicode.GetString(head, 2, (head.Length - 2) And Not 1)}
        If odd = 0 Then
            Dim t = System.Text.Encoding.UTF8.GetString(head), bad = t.IndexOf(ChrW(&HFFFD))
            Return New PreviewData With {.Text = If(bad >= 0 AndAlso bad < t.Length - 3, System.Text.Encoding.Latin1.GetString(head), t)}
        End If
        Dim out As New System.Text.StringBuilder()
        For i = 0 To Math.Min(head.Length, 96) - 1 Step 6
            Dim row = head.AsSpan(i, Math.Min(6, head.Length - i)).ToArray()
            out.Append(String.Join(" ", row.Select(Function(b) b.ToString("X2"))).PadRight(19)).Append(New String(row.Select(Function(b) If(b >= 32 AndAlso b < 127, ChrW(b), "."c)).ToArray())).Append(vbLf)
        Next
        Return New PreviewData With {.Text = out.ToString().TrimEnd()}
    End Function
End Module

''' <summary>The right side of the results: the picture, the film, the sound or the text of the chosen file.</summary>
Public Class PreviewPane
    Inherits Panel
    Private ReadOnly _picture As New PictureBox With {.SizeMode = PictureBoxSizeMode.Zoom, .Cursor = Cursors.Hand}
    Private ReadOnly _play As New FlatButton(Tr("Play"), Look.Normal, "play")
    Private ReadOnly _text As New TextLine("", New Font("Consolas", 9.0F * Theme.Extra))
    Private ReadOnly _name As New TextLine("", Theme.Bold) With {.OneLine = True}, _facts As New TextLine("", Theme.Small, True), _note As New TextLine("", Theme.Small)
    Private ReadOnly _few As New SemaphoreSlim(2)
    Private _file As FoundFile
    Private _data As PreviewData
    Private _turn As Integer
    Private _playing As CancellationTokenSource
    Private _player As Media.SoundPlayer

    Public Sub New()
        DoubleBuffered = True
        SetStyle(ControlStyles.ResizeRedraw, True)
        BackColor = Theme.Back
        For Each c In New Control() {_picture, _play, _note, _name, _facts, _text}
            c.BackColor = Theme.Surface
            Controls.Add(c)
        Next
        _play.Width = Math.Max(_play.Width, TextRenderer.MeasureText(Tr("Stop"), _play.Font).Width + Px(58))
        AddHandler _play.Click, Sub() If _playing Is Nothing AndAlso _player Is Nothing Then Play() Else StopPlaying()
        AddHandler _picture.Click, Sub() Enlarge()
        Display(Nothing)
    End Sub

    Friend ReadOnly Property IsLoading As Boolean
        Get
            Return _file IsNot Nothing AndAlso _data Is Nothing
        End Get
    End Property

    ''' <summary>For the self-test: what is really there.</summary>
    Friend Function StateForTest() As String
        Dim b = TryCast(_picture.Image, Bitmap)
        Return If(b Is Nothing, "no picture", b.Width & "x" & b.Height & " " & b.GetPixel(b.Width \ 2, b.Height \ 2).ToString()) & If(_play.Visible, " play", "") & " note """ & _note.Text & """ text " & _text.Text.Length
    End Function
    Friend Sub PlayForTest()
        _play.PerformClick()
    End Sub

    Protected Overrides Sub OnPaintBackground(e As PaintEventArgs)
        MyBase.OnPaintBackground(e)
        FillRound(e.Graphics, New RectangleF(0.5F, 0.5F, Width - 1.5F, Height - 1.5F), Px(10), Theme.Surface, Theme.Line)
    End Sub

    Private Sub SetPicture(b As Bitmap)
        Dim old = _picture.Image
        _picture.Image = b
        old?.Dispose()
    End Sub

    Public Async Sub Display(f As FoundFile)
        If f IsNot Nothing AndAlso f Is _file Then Return
        StopPlaying()
        _file = f
        _data = Nothing
        _turn += 1
        Dim turn = _turn
        SetPicture(Nothing)
        _picture.Visible = False
        _play.Visible = False
        _text.Say("")
        If f Is Nothing Then
            _name.Say(Tr("Preview"))
            _facts.Say(Tr("Click a file to see it before you save it."))
            _note.Say("")
            Place()
            Return
        End If
        _name.Say(f.Name)
        _facts.Say(Facts(f, TimeSpan.Zero))
        _note.Say(Tr("Opening..."), Theme.Muted)
        Place()
        Dim data As PreviewData = Nothing
        Await _few.WaitAsync()
        Try
            ' while moving through the list with the arrow keys only the last file counts
            If turn = _turn Then data = Await Task.Run(Function() PreviewLoader.Load(f))
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is ObjectDisposedException OrElse TypeOf ex Is OutOfMemoryException
            data = New PreviewData With {.Note = ex.Message}
        Finally
            _few.Release()
        End Try
        If turn <> _turn OrElse IsDisposed Then
            data?.Picture?.Dispose()
            Return
        End If
        _data = data
        SetPicture(data.Picture)
        data.Picture = Nothing          ' the box owns it now
        _picture.Visible = _picture.Image IsNot Nothing
        _play.Visible = data.IsVideo OrElse data.Wav IsNot Nothing
        _facts.Say(Facts(f, data.Length))
        _note.Say(data.Note, Theme.Warn)
        _text.Say(data.Text)
        Place()
        Invalidate(True)
    End Sub

    Private Shared Function Facts(f As FoundFile, length As TimeSpan) As String
        Dim lines As New List(Of String) From {Fmt.Bytes(f.Size) & If(length > TimeSpan.Zero, " · " & If(length.TotalHours >= 1, length.ToString("h\:mm\:ss"), length.ToString("m\:ss")), "") & " · " & Words.OfState(f),
                                               Tr("Found by: {0}", Words.OfMethod(f.Method)), Tr("Folder: {0}", ResultsView.FolderText(f))}
        If f.Modified.HasValue Then lines.Add(If(f.Method = Method.Contents, Tr("Taken: {0}", f.Modified.Value.ToString("g")), Tr("Changed: {0}", f.Modified.Value.ToLocalTime().ToString("g"))))
        If f.DeletedAt.HasValue Then lines.Add(Tr("Deleted: {0}", f.DeletedAt.Value.ToLocalTime().ToString("g")))
        If f.Extents.Length > 1 Then lines.Add(Tr("In {0} pieces", Fmt.Number(f.Extents.Length)))
        If f.Encrypted Then lines.Add(Tr("Encrypted by Windows (EFS): only its owner can open it"))
        Return String.Join(vbLf, lines)
    End Function

    ' ---------- playing ----------

    Private Sub ShowPlaying(on_ As Boolean)
        _play.Text = If(on_, Tr("Stop"), Tr("Play"))
        _play.GlyphName = If(on_, "stop", "play")
        _play.Invalidate()
    End Sub

    Friend Sub StopPlaying()
        _playing?.Cancel()
        _playing = Nothing
        _player?.Stop()
        _player?.Dispose()
        _player = Nothing
        ShowPlaying(False)
    End Sub

    Private Async Sub Play()
        If _data Is Nothing Then Return
        If _data.Wav IsNot Nothing Then
            Try
                _player = New Media.SoundPlayer(New MemoryStream(_data.Wav))
                _player.Play()
                ShowPlaying(True)
                Dim mine = _player
                Await Task.Delay(CInt(Math.Min(65000, (_data.Wav.Length - 44) * 1000L \ Math.Max(1, BitConverter.ToInt32(_data.Wav, 28)))))
                If mine Is _player Then StopPlaying()
            Catch ex As InvalidOperationException
                StopPlaying()
            End Try
            Return
        End If
        Dim source As New CancellationTokenSource(), f = _file, cancel = source.Token
        _playing = source
        ShowPlaying(True)
        Dim show_ As IProgress(Of Bitmap) = New Progress(Of Bitmap)(Sub(b)
                                                                        If cancel.IsCancellationRequested OrElse IsDisposed Then b.Dispose() Else SetPicture(b)
                                                                    End Sub)
        Try
            Await Task.Run(Sub()
                               Using r = MediaReader.Open(f, False)
                                   Dim clock = Stopwatch.StartNew(), first As TimeSpan? = Nothing, time = TimeSpan.Zero
                                   While Not cancel.IsCancellationRequested
                                       ' too late already: the next one, so that a slow PC keeps the right speed
                                       Dim b = r.NextFrame(960, time, Function(t) Not first.HasValue OrElse t - first.Value > clock.Elapsed - TimeSpan.FromMilliseconds(80) OrElse cancel.IsCancellationRequested)
                                       If b Is Nothing Then Exit While
                                       If Not first.HasValue Then
                                           first = time
                                           clock.Restart()
                                       End If
                                       Dim wait_ = time - first.Value - clock.Elapsed
                                       If wait_ > TimeSpan.Zero Then cancel.WaitHandle.WaitOne(If(wait_.TotalSeconds > 2, TimeSpan.FromSeconds(2), wait_))
                                       show_.Report(b)
                                   End While
                               End Using
                           End Sub)
        Catch ex As Exception When TypeOf ex Is InvalidDataException OrElse TypeOf ex Is IOException OrElse TypeOf ex Is COMException OrElse TypeOf ex Is ObjectDisposedException
        End Try
        If _playing Is source Then StopPlaying()
    End Sub

    Private Sub Enlarge()
        If _picture.Image Is Nothing OrElse (_data IsNot Nothing AndAlso _data.Wav IsNot Nothing) Then Return
        StopPlaying()
        Dim area = Screen.FromControl(Me).WorkingArea, copy_ As New Bitmap(_picture.Image)
        Using d As New Form With {.Text = _file?.Name, .Icon = Theme.AppIcon(32), .BackColor = Color.Black, .StartPosition = FormStartPosition.CenterParent, .ShowInTaskbar = False, .MinimizeBox = False, .KeyPreview = True,
                                  .AutoScaleMode = AutoScaleMode.None, .Size = New Size(CInt(area.Width * 0.8), CInt(area.Height * 0.85))}
            Dim p As New PictureBox With {.Dock = DockStyle.Fill, .SizeMode = PictureBoxSizeMode.Zoom, .Image = copy_}
            d.Controls.Add(p)
            AddHandler p.Click, Sub() d.Close()
            AddHandler d.KeyDown, Sub(s, e) If e.KeyCode = Keys.Escape Then d.Close()
            AddHandler d.HandleCreated, Sub() Theme.TitleBar(d)
            d.ShowDialog(FindForm())
        End Using
        copy_.Dispose()
    End Sub

    Private Sub Place()
        Dim pad = Px(16), w = Math.Max(20, Width - pad * 2), y = pad
        If _picture.Image IsNot Nothing Then
            Dim i = _picture.Image, h = CInt(Math.Min(Height * 0.55, Math.Max(Px(60), w * CDbl(i.Height) / i.Width)))
            _picture.SetBounds(pad, y, w, h) : y += h + Px(12)
        End If
        If _play.Visible Then
            _play.Location = New Point(pad, y) : y += _play.Height + Px(12)
        End If
        _name.SetBounds(pad, y, w, _name.HeightFor(w)) : y += _name.Height + Px(4)
        _facts.SetBounds(pad, y, w, Math.Max(1, Math.Min(_facts.HeightFor(w), Height - y - Px(4)))) : y += _facts.Height + Px(10)
        _note.Visible = _note.Text <> ""
        If _note.Visible Then
            _note.SetBounds(pad, y, w, Math.Max(1, Math.Min(_note.HeightFor(w), Height - y - pad))) : y += _note.Height + Px(10)
        End If
        _text.Visible = _text.Text <> "" AndAlso Height - y - pad > Px(20)
        If _text.Visible Then _text.SetBounds(pad, y, w, Height - y - pad)
    End Sub
    Protected Overrides Sub OnClientSizeChanged(e As EventArgs)
        MyBase.OnClientSizeChanged(e)
        If _text IsNot Nothing Then Place()
    End Sub
    Protected Overrides Sub OnVisibleChanged(e As EventArgs)
        MyBase.OnVisibleChanged(e)
        If Not Visible AndAlso _play IsNot Nothing Then StopPlaying()
    End Sub
    Protected Overrides Sub Dispose(disposing As Boolean)
        If disposing Then
            _playing?.Cancel()
            _player?.Dispose()
        End If
        MyBase.Dispose(disposing)
    End Sub
End Class
