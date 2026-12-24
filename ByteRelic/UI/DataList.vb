Imports System.Collections.Generic
Imports System.Drawing
Imports System.Linq
Imports System.Runtime.InteropServices
Imports System.Windows.Forms

''' <summary>One column of a DataList.</summary>
Public Class ListColumn
    Public Property Title As String
    Public Property Width As Integer
    Public Property Right As Boolean
    Public Property Fill As Double
    Public Property Hidden As Boolean
    Public Sub New(title_ As String, width_ As Integer, Optional right_ As Boolean = False, Optional fill_ As Double = 0)
        Title = title_
        Width = Px(width_)
        Right = right_
        Fill = fill_
    End Sub
End Class

''' <summary>A list for hundreds of thousands of rows: Windows only asks for the rows that can be seen.</summary>
Public Class DataList
    Inherits ListView
    Private ReadOnly _columns As ListColumn()
    Private _fitting As Boolean
    Public Property Cells As Func(Of Integer, String())
    Public Property ColorOf As Func(Of Integer, Integer, Color)
    Public Property GlyphOf As Func(Of Integer, String)
    ''' <summary>Nothing = no tick boxes.</summary>
    Public Property TickOf As Func(Of Integer, Boolean)
    Public Property SortColumn As Integer
    Public Property Descending As Boolean
    Public Event Ticked(rows As Integer())
    Public Event SortChanged()

    Public Sub New(name_ As String, ParamArray columns_ As ListColumn())
        SetStyle(ControlStyles.OptimizedDoubleBuffer Or ControlStyles.AllPaintingInWmPaint, True)
        DoubleBuffered = True
        View = View.Details
        VirtualMode = True
        FullRowSelect = True
        HideSelection = False
        OwnerDraw = True
        BorderStyle = BorderStyle.None
        BackColor = Theme.Surface
        ForeColor = Theme.Fore
        Font = Theme.Body
        AccessibleName = name_
        SmallImageList = New ImageList With {.ImageSize = New Size(1, Px(28))}
        _columns = columns_
        For Each c In columns_
            Columns.Add(c.Title, c.Width, If(c.Right, HorizontalAlignment.Right, HorizontalAlignment.Left))
        Next
        Theme.ScrollBars(Me)
    End Sub

    Public Sub SetCount(n As Integer)
        If VirtualListSize > 0 Then SelectedIndices.Clear()
        _count = n
        VirtualListSize = n
        Fit()
        Invalidate()
    End Sub

    Public Function SelectedRows() As Integer()
        Return SelectedIndices.Cast(Of Integer)().ToArray()
    End Function

    Protected Overrides Sub OnRetrieveVirtualItem(e As RetrieveVirtualItemEventArgs)
        ' Windows can still ask for rows of the list as it was a moment ago
        If e.ItemIndex >= 0 AndAlso e.ItemIndex < _count Then
            e.Item = New ListViewItem(Cells(e.ItemIndex))
        Else
            e.Item = New ListViewItem(_columns.Select(Function(c) "").ToArray())
        End If
    End Sub
    Private _count As Integer

    Private Const Notify As Integer = &H204E          ' WM_REFLECT + WM_NOTIFY
    ''' <summary>
    ''' In a virtual list Windows reports changes of "all rows" as row -1, and a drag can start on no row at all. Windows Forms
    ''' then looks for that row and fails (ArgumentOutOfRangeException), so these messages are taken care of here.
    ''' </summary>
    Protected Overrides Sub WndProc(ByRef m As Message)
        If m.Msg = Notify AndAlso m.LParam <> IntPtr.Zero Then
            Select Case Marshal.ReadInt32(m.LParam, 16)
                Case -109, -111 : Return                         ' dragging rows is not used
                Case -101                                        ' a row changed: NMLISTVIEW
                    Dim row = Marshal.ReadInt32(m.LParam, 24)
                    If row < -1 OrElse row >= VirtualListSize Then Return
                    ' the bits of Windows' own tick boxes, which are not used either
                    For Each at In {32, 36}
                        Marshal.WriteInt32(m.LParam, at, Marshal.ReadInt32(m.LParam, at) And Not &HF000)
                    Next
            End Select
        End If
        MyBase.WndProc(m)
    End Sub

    ''' <summary>A column with nothing in it gives its place to the others.</summary>
    Public Sub ShowColumn(index As Integer, on_ As Boolean)
        If _columns(index).Hidden <> on_ Then Return
        _columns(index).Hidden = Not on_
        Fit()
    End Sub

    Private Sub Fit()
        If _fitting OrElse _columns Is Nothing OrElse Columns.Count <> _columns.Length Then Return
        _fitting = True
        Dim left_ = ClientSize.Width - _columns.Where(Function(c) c.Fill = 0 AndAlso Not c.Hidden).Sum(Function(c) c.Width), used = 0, last = -1
        For i = 0 To _columns.Length - 1
            Dim w = If(_columns(i).Hidden, 0, If(_columns(i).Fill = 0, _columns(i).Width, Math.Max(_columns(i).Width, CInt(left_ * _columns(i).Fill))))
            If _columns(i).Fill > 0 Then last = i
            If Columns(i).Width <> w Then Columns(i).Width = w
            used += w
        Next
        If last >= 0 AndAlso used <> ClientSize.Width AndAlso Columns(last).Width + ClientSize.Width - used >= _columns(last).Width Then Columns(last).Width += ClientSize.Width - used
        _fitting = False
    End Sub
    Protected Overrides Sub OnClientSizeChanged(e As EventArgs)
        MyBase.OnClientSizeChanged(e)
        Fit()
    End Sub

    Private ReadOnly Property TickSize As Integer
        Get
            Return Px(18)
        End Get
    End Property

    Protected Overrides Sub OnMouseDown(e As MouseEventArgs)
        If TickOf IsNot Nothing AndAlso e.Button = MouseButtons.Left AndAlso e.X < Px(34) Then
            Dim hit = HitTest(e.Location)
            If hit.Item IsNot Nothing AndAlso hit.Item.Index >= 0 AndAlso hit.Item.Index < _count Then
                RaiseEvent Ticked({hit.Item.Index})
                Invalidate()
                Return
            End If
        End If
        MyBase.OnMouseDown(e)
    End Sub
    Protected Overrides Sub OnKeyDown(e As KeyEventArgs)
        If TickOf IsNot Nothing AndAlso e.KeyCode = Keys.Space AndAlso SelectedIndices.Count > 0 Then
            RaiseEvent Ticked(SelectedRows())
            Invalidate()
            e.Handled = True
            e.SuppressKeyPress = True
        ElseIf e.Control AndAlso e.KeyCode = Keys.A AndAlso VirtualListSize > 0 Then
            For i = 0 To Math.Min(VirtualListSize, 20000) - 1
                SelectedIndices.Add(i)
            Next
            e.Handled = True
        End If
        MyBase.OnKeyDown(e)
    End Sub
    Protected Overrides Sub OnColumnClick(e As ColumnClickEventArgs)
        If SortColumn = e.Column Then Descending = Not Descending Else Descending = False
        SortColumn = e.Column
        RaiseEvent SortChanged()
        MyBase.OnColumnClick(e)
    End Sub

    Protected Overrides Sub OnDrawColumnHeader(e As DrawListViewColumnHeaderEventArgs)
        Using b As New SolidBrush(Theme.Hover), p As New Pen(Theme.Line)
            e.Graphics.FillRectangle(b, e.Bounds)
            e.Graphics.DrawLine(p, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1)
        End Using
        Dim text_ = e.Header.Text & If(SortColumn = e.ColumnIndex, If(Descending, "  ↓", "  ↑"), "")
        TextRenderer.DrawText(e.Graphics, text_, Theme.Small, Rectangle.Inflate(e.Bounds, -Px(8), 0), Theme.Muted,
                              TextFormatFlags.VerticalCenter Or TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPrefix Or If(_columns(e.ColumnIndex).Right, TextFormatFlags.Right, TextFormatFlags.Left))
    End Sub
    Protected Overrides Sub OnDrawItem(e As DrawListViewItemEventArgs)
    End Sub
    Protected Overrides Sub OnDrawSubItem(e As DrawListViewSubItemEventArgs)
        Dim row = e.ItemIndex, g = e.Graphics
        If row < 0 OrElse row >= _count OrElse _columns(e.ColumnIndex).Hidden Then Return
        Using b As New SolidBrush(If(SelectedIndices.Contains(row), Theme.AccentSoft, Theme.Surface))
            g.FillRectangle(b, e.Bounds)
        End Using
        Dim r = Rectangle.Inflate(e.Bounds, -Px(8), 0), color_ = If(e.ColumnIndex = 0, Theme.Fore, Theme.Muted)
        If ColorOf IsNot Nothing Then
            Dim own = ColorOf(row, e.ColumnIndex)
            If Not own.IsEmpty Then color_ = own
        End If
        If e.ColumnIndex = 0 Then
            Dim x = e.Bounds.X + Px(10), y = e.Bounds.Y + (e.Bounds.Height - TickSize) \ 2
            If TickOf IsNot Nothing Then
                Dim on_ = TickOf(row)
                FillRound(g, New RectangleF(x, y, TickSize - 1, TickSize - 1), Px(4), If(on_, Theme.Accent, Theme.Field), If(on_, Theme.Accent, Theme.Edge))
                If on_ Then Glyph(g, "check", New RectangleF(x + Px(1), y + Px(1), TickSize - Px(3), TickSize - Px(3)), Theme.OnAccent)
                x += Px(28)
            End If
            If GlyphOf IsNot Nothing Then
                Glyph(g, GlyphOf(row), New RectangleF(x, y, Px(18), Px(18)), Theme.Accent)
                x += Px(26)
            End If
            r = New Rectangle(x, e.Bounds.Y, e.Bounds.Right - x - Px(6), e.Bounds.Height)
            g.SmoothingMode = Drawing2D.SmoothingMode.Default
        End If
        TextRenderer.DrawText(g, e.SubItem.Text, Theme.Body, r, color_,
                              TextFormatFlags.VerticalCenter Or TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPrefix Or TextFormatFlags.SingleLine Or If(_columns(e.ColumnIndex).Right, TextFormatFlags.Right, TextFormatFlags.Left))
    End Sub
End Class

''' <summary>A drive to choose: like a radio button with two lines.</summary>
Public Class PlaceRow
    Inherits Control
    Public ReadOnly Property Place As Place
    Private _selected, _over As Boolean
    Public Sub New(p As Place)
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw Or ControlStyles.SupportsTransparentBackColor Or ControlStyles.Selectable, True)
        SetStyle(ControlStyles.StandardDoubleClick, False)
        Place = p
        BackColor = Color.Transparent
        Text = p.Title
        Height = Px(58)
        TabStop = True
        Cursor = Cursors.Hand
        AccessibleRole = AccessibleRole.RadioButton
        AccessibleName = p.Title & ", " & p.Detail
    End Sub
    Public Property Selected As Boolean
        Get
            Return _selected
        End Get
        Set(value As Boolean)
            _selected = value
            Invalidate()
        End Set
    End Property
    Protected Overrides Sub OnMouseEnter(e As EventArgs)
        _over = True : Invalidate() : MyBase.OnMouseEnter(e)
    End Sub
    Protected Overrides Sub OnMouseLeave(e As EventArgs)
        _over = False : Invalidate() : MyBase.OnMouseLeave(e)
    End Sub
    Protected Overrides Sub OnClick(e As EventArgs)
        Focus() : MyBase.OnClick(e)
    End Sub
    Protected Overrides Sub OnKeyDown(e As KeyEventArgs)
        MyBase.OnKeyDown(e)
        If e.KeyCode = Keys.Space Then OnClick(EventArgs.Empty)
    End Sub
    Protected Overrides Sub OnGotFocus(e As EventArgs)
        Invalidate() : MyBase.OnGotFocus(e)
    End Sub
    Protected Overrides Sub OnLostFocus(e As EventArgs)
        Invalidate() : MyBase.OnLostFocus(e)
    End Sub
    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim g = e.Graphics, r As New RectangleF(1, 1, Width - 3, Height - 3)
        FillRound(g, r, Px(8), If(_selected, Theme.AccentSoft, If(_over, Theme.Hover, Theme.Surface)), If(_selected OrElse Focused, Theme.Accent, Theme.Line), If(_selected, Px(1) * 1.6F, 1))
        Dim s = Px(24)
        Glyph(g, If(Place.Image <> "", "copy", If(Place.IsWhole, "disk", If(Place.IsUsb, "usb", "drive"))), New RectangleF(Px(16), (Height - s) / 2.0F, s, s), If(_selected, Theme.Accent, Theme.Muted))
        Dim x = Px(54), h1 = TextRenderer.MeasureText("Ag", Theme.Bold).Height, h2 = TextRenderer.MeasureText("Ag", Theme.Small).Height, y = (Height - h1 - h2) \ 2
        Dim flags = TextFormatFlags.NoPrefix Or TextFormatFlags.EndEllipsis Or TextFormatFlags.SingleLine Or TextFormatFlags.NoPadding, w = Width - x - Px(44)
        TextRenderer.DrawText(g, Place.Title, Theme.Bold, New Rectangle(x, y, w, h1), Theme.Fore, flags)
        TextRenderer.DrawText(g, Place.Detail, Theme.Small, New Rectangle(x, y + h1, w, h2), Theme.Muted, flags)
        If _selected Then Glyph(g, "check", New RectangleF(Width - Px(36), (Height - Px(20)) / 2.0F, Px(20), Px(20)), Theme.Accent)
    End Sub
End Class

''' <summary>The drives to choose from, with their two buttons.</summary>
Public Class PlaceList
    Inherits Stack
    Public ReadOnly Property Current As Place
    Public Event Changed()
    Public Sub New()
        Gap = Px(8)
    End Sub
    Public Sub Fill(places As List(Of Place))
        Dim before = Current?.Path & Current?.Image, old = Controls.Cast(Of Control)().ToArray()
        Controls.Clear()
        For Each c In old
            c.Dispose()
        Next
        _Current = Nothing
        For Each p In places
            Dim row As New PlaceRow(p)
            AddHandler row.Click, Sub() Choose(row.Place)
            Controls.Add(row)
        Next
        Dim again = places.FirstOrDefault(Function(p) p.Path & p.Image = before)
        If again IsNot Nothing Then Choose(again) Else RaiseEvent Changed()
        Relayout(Me)
    End Sub
    Public Sub Choose(p As Place)
        _Current = p
        For Each r In Controls.OfType(Of PlaceRow)()
            r.Selected = r.Place Is p
        Next
        RaiseEvent Changed()
    End Sub
End Class
