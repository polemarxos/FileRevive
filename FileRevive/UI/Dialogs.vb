Imports System.Drawing
Imports System.Windows.Forms

''' <summary>A small window that is exactly as tall as its content.</summary>
Public Class DialogBase
    Inherits Form
    Protected ReadOnly Property Content As New Stack With {.Gap = Px(12)}
    Protected ReadOnly Property Message As New TextLine("")
    Private ReadOnly _width As Integer

    Public Sub New(title As String, width_ As Integer)
        Text = "FileRevive"
        AutoScaleMode = AutoScaleMode.None
        FormBorderStyle = FormBorderStyle.FixedDialog
        MaximizeBox = False
        MinimizeBox = False
        ShowInTaskbar = False
        StartPosition = FormStartPosition.CenterParent
        BackColor = Theme.Surface
        Font = Theme.Body
        Icon = Theme.AppIcon(32)
        _width = Px(width_)
        Content.AddAll(New TextLine(title, Theme.Section))
        Controls.Add(Content)
    End Sub

    Protected Sub Finish(main As FlatButton, cancel As FlatButton)
        Content.AddAll(Message)
        Content.Show_(Message, False)
        Dim buttons As New Row(Nothing) With {.ToRight = True, .Height = Px(38)}
        If cancel IsNot Nothing Then
            cancel.DialogResult = DialogResult.Cancel
            AddHandler cancel.Click, Sub()
                                         DialogResult = DialogResult.Cancel
                                         Close()
                                     End Sub
            buttons.Controls.Add(cancel)
            CancelButton = cancel
        End If
        buttons.Controls.Add(main)
        Content.AddAll(Stack.Spaced(buttons, 8))
        Arrange()
    End Sub

    Protected Sub Problem(text_ As String)
        Content.Show_(Message, text_ <> "")
        Message.Say(text_, Theme.Danger)
    End Sub

    Public Sub Arrange()
        Dim pad = Px(24), h = Content.HeightFor(_width - pad * 2)
        ClientSize = New Size(_width, h + pad * 2)
        Content.SetBounds(pad, pad, _width - pad * 2, h)
    End Sub

    Protected Overrides Sub OnHandleCreated(e As EventArgs)
        MyBase.OnHandleCreated(e)
        Theme.TitleBar(Me)
    End Sub
End Class

Public Class AskDialog
    Inherits DialogBase
    Private ReadOnly _main As FlatButton
    Public Sub New(title As String, text_ As String, main As String, Optional cancel As String = "", Optional danger As Boolean = False)
        MyBase.New(title, 480)
        Content.AddAll(New TextLine(text_))
        _main = New FlatButton(main, If(danger, Look.Danger, Look.Primary))
        AddHandler _main.Click, Sub()
                                    DialogResult = DialogResult.OK
                                    Close()
                                End Sub
        Dim no = If(cancel = "", Nothing, New FlatButton(cancel))
        Finish(_main, no)
        If no Is Nothing Then CancelButton = _main
        ' a dangerous question starts on the safe answer
        AddHandler Shown, Sub() ActiveControl = If(danger AndAlso no IsNot Nothing, no, _main)
    End Sub

    ''' <summary>The self-test answers questions by itself.</summary>
    Public Shared Property AutoAnswer As Func(Of String, Boolean)

    Public Shared Function Ask(owner As IWin32Window, title As String, text_ As String, main As String, cancel As String, Optional danger As Boolean = False) As Boolean
        If AutoAnswer IsNot Nothing Then Return AutoAnswer.Invoke(title & ": " & text_)
        Using d As New AskDialog(title, text_, main, cancel, danger)
            Return d.ShowDialog(owner) = DialogResult.OK
        End Using
    End Function

    Public Shared Sub Tell(owner As IWin32Window, title As String, text_ As String)
        If AutoAnswer IsNot Nothing Then
            AutoAnswer.Invoke(title & ": " & text_)
            Return
        End If
        Using d As New AskDialog(title, text_, Tr("OK"))
            d.ShowDialog(owner)
        End Using
    End Sub
End Class
