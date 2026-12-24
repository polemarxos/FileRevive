Imports System.Collections.Generic
Imports System.Drawing
Imports System.IO
Imports System.Linq
Imports System.Windows.Forms

Public Class MainForm
    Inherits Form

    Private _side As Panel
    Private _host As Panel
    Private ReadOnly _nav As New List(Of NavButton)
    Private ReadOnly _pages As New List(Of Page)
    Private _current As Integer = 0
    Private _update As UpdateNotice
    Private _updateTop As Integer

    Public Sub New()
        Text = "FileRevive"
        AutoScaleMode = AutoScaleMode.None
        Icon = Theme.AppIcon(32)
        StartPosition = FormStartPosition.CenterScreen
        Dim area = Screen.PrimaryScreen.WorkingArea
        Size = New Size(Math.Min(Px(1280), area.Width), Math.Min(Px(820), area.Height))
        MinimumSize = New Size(Math.Min(Px(1020), area.Width), Math.Min(Px(560), area.Height))
        Build()
        AddHandler Updater.Found, AddressOf ShowUpdateNotice
    End Sub

    ''' <summary>Makes everything in the window, also again after a change of language or colours.</summary>
    Private Sub Build()
        SuspendLayout()
        Dim old = Controls.Cast(Of Control)().ToArray()
        Controls.Clear()
        For Each c In old
            c.Dispose()
        Next
        _nav.Clear()
        _pages.Clear()
        BackColor = Theme.Back
        Font = Theme.Body
        _host = New Panel With {.Dock = DockStyle.Fill, .BackColor = Theme.Back}
        _side = New Panel With {.Dock = DockStyle.Left, .BackColor = Theme.SideBack}

        Dim logo As New PictureBox With {.Image = Theme.AppIcon(64).ToBitmap(), .SizeMode = PictureBoxSizeMode.Zoom, .Bounds = New Rectangle(Px(20), Px(22), Px(40), Px(40))}
        Dim name_ As New SideLabel("FileRevive", New Font("Segoe UI Semibold", 14.0F * Theme.Extra), Color.White) With {.Location = New Point(Px(70), Px(20))}
        Dim sub_ As New SideLabel(Tr("File recovery"), Theme.Small, Theme.SideMuted) With {.Location = New Point(Px(70), Px(20) + name_.Height)}
        _side.Controls.AddRange({logo, name_, sub_})
        Dim recover As New RecoverPage(), history As New HistoryPage(), copy_ As New CopyPage(), settings_ As New SettingsPage()
        AddHandler recover.Finished, Sub(job) history.Fill(job)
        AddHandler history.Wanted, Sub(f)
                                       Go(0)
                                       recover.Reveal(f)
                                   End Sub
        AddHandler copy_.SearchWanted, Sub(file_) OpenImage(file_)
        AddHandler settings_.LookChanged, Sub() BeginInvoke(Sub() ChangeLook())
        AddHandler settings_.UpdateReady, Sub(folder) BeginInvoke(Sub() Restart(folder))
        AddNav(Tr("Recover files"), "search", recover)
        AddNav(Tr("Deletion history"), "clock", history)
        AddNav(Tr("Disk copy"), "copy", copy_)
        AddNav(Tr("Methods"), "info", New MethodsPage())
        AddNav(Tr("Settings"), "gear", settings_)
        Dim w = Px(220)
        For Each b In _nav
            w = Math.Max(w, TextRenderer.MeasureText(b.Text, b.Font).Width + Px(44) + Px(16) + Px(24))
        Next
        _side.Width = Math.Max(w, Px(70) + sub_.Width + Px(18))
        Dim y = Px(92)
        For Each b In _nav
            b.SetBounds(Px(12), y, _side.Width - Px(24), Px(44))
            y += Px(48)
        Next
        _updateTop = y + Px(12)
        _update = New UpdateNotice() With {.Visible = False}
        AddHandler _update.Click, Sub()
                                      Go(4)
                                      DirectCast(_pages(4), SettingsPage).ShowUpdates()
                                  End Sub
        _side.Controls.Add(_update)
        Controls.Add(_host)
        Controls.Add(_side)
        ResumeLayout()
        Go(_current)
        ShowUpdateNotice()
        If IsHandleCreated Then Theme.TitleBar(Me)
    End Sub

    Private Sub ShowUpdateNotice()
        If IsDisposed OrElse _update Is Nothing Then Return
        Dim info = Updater.Available
        _update.Visible = info IsNot Nothing
        If info Is Nothing Then Return
        _update.Text = Tr("Update available")
        _update.Detail = Tr("Version {0} is ready. Click to update.", info.Version.ToString())
        _update.AccessibleName = _update.Text & ". " & _update.Detail
        Dim w = _side.Width - Px(24)
        _update.SetBounds(Px(12), _updateTop, w, _update.HeightFor(w))
        _update.Invalidate()
    End Sub

    Private Sub Restart(folder As String)
        If PageBusy() OrElse Not AskDialog.Ask(Me, Tr("Update now?"), Tr("FileRevive closes and starts again in a few seconds. The results of the last search are not kept."), Tr("Update"), Tr("Cancel")) Then Return
        Log.Write("Updating to " & Updater.Available?.Version?.ToString())
        Updater.ApplyAndRestart(folder)
        Close()
    End Sub

    Private Class SideLabel
        Inherits TextLine
        Private ReadOnly _c As Color
        Public Sub New(text As String, font_ As Font, color_ As Color)
            MyBase.New(text, font_)
            _c = color_
        End Sub
        Protected Overrides Sub OnPaint(e As PaintEventArgs)
            TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, _c, TextFormatFlags.NoPadding Or TextFormatFlags.NoPrefix)
        End Sub
    End Class

    Private Sub AddNav(text_ As String, glyph_ As String, page_ As Page)
        Dim b As New NavButton(text_, glyph_), index = _nav.Count
        AddHandler b.Click, Sub() Go(index)
        _nav.Add(b)
        _side.Controls.Add(b)
        page_.Visible = False
        _pages.Add(page_)
        _host.Controls.Add(page_)
    End Sub

    Friend Sub Go(index As Integer)
        _current = index
        For i = 0 To _pages.Count - 1
            _nav(i).Selected = i = index
            _pages(i).Visible = i = index
        Next
        _pages(index).Entered()
        If _pages(index).Content.Visible Then _pages(index).Arrange()
    End Sub

    Friend ReadOnly Property PageAt(index As Integer) As Page
        Get
            Return _pages(index)
        End Get
    End Property

    Private Function PageBusy() As Boolean
        Return _pages.Any(Function(p) p.IsBusy)
    End Function

    Friend Sub ChangeLook()
        If PageBusy() OrElse DirectCast(_pages(0), RecoverPage).HasResults Then
            AskDialog.Tell(Me, Tr("One moment"), Tr("The new look appears the next time you start FileRevive, so that the results of your search are not lost."))
            Return
        End If
        Lang.Init(AppSettings.Current.Language)
        Theme.Init(AppSettings.Current.Theme)
        Build()
    End Sub

    ''' <summary>A disk copy, given on the command line or just made.</summary>
    Public Sub OpenImage(file_ As String)
        Go(0)
        If Not DirectCast(_pages(0), RecoverPage).IsBusy Then DirectCast(_pages(0), RecoverPage).UseImage(file_)
    End Sub

    Protected Overrides Sub OnHandleCreated(e As EventArgs)
        MyBase.OnHandleCreated(e)
        Theme.TitleBar(Me)
    End Sub

    Protected Overrides Sub WndProc(ByRef m As Message)
        If m.Msg = Program.ShowMessage AndAlso Program.ShowMessage <> 0 Then
            If WindowState = FormWindowState.Minimized Then WindowState = FormWindowState.Normal
            Activate()
        End If
        MyBase.WndProc(m)
    End Sub

    Protected Overrides Sub OnFormClosing(e As FormClosingEventArgs)
        MyBase.OnFormClosing(e)
        If e.CloseReason = CloseReason.UserClosing AndAlso PageBusy() Then
            e.Cancel = True
            AskDialog.Tell(Me, Tr("A job is still running"), Tr("Wait for it to finish, or stop it first."))
        End If
    End Sub

    Protected Overrides Sub OnFormClosed(e As FormClosedEventArgs)
        RemoveHandler Updater.Found, AddressOf ShowUpdateNotice
        MyBase.OnFormClosed(e)
    End Sub
End Class
