Imports System.Drawing
Imports System.IO
Imports System.Threading.Tasks
Imports System.Windows.Forms

Public Class SettingsPage
    Inherits Page

    ''' <summary>The language or the colours changed: the window builds itself again.</summary>
    Public Event LookChanged()
    ''' <summary>The new version is downloaded and checked; the window closes and restarts.</summary>
    Public Event UpdateReady(folder As String)
    Private _updating As Boolean
    Private ReadOnly _updateCard As Card

    Public Sub ShowUpdates()
        AutoScrollPosition = Point.Empty
        ShowOnScreen(_updateCard)
    End Sub

    Public Overrides ReadOnly Property IsBusy As Boolean
        Get
            Return _updating
        End Get
    End Property

    Public Sub New()
        MyBase.New(Tr("Settings"), Tr("Your files and their names never leave this PC."))
        Dim s = AppSettings.Current
        Dim lang_ As New Choices(If(s.Language = "el", 1, If(s.Language = "en", 2, 0)), Tr("Like Windows"), "Ελληνικά", "English")
        AddHandler lang_.Changed, Sub(i)
                                      s.Language = {"", "el", "en"}(i)
                                      s.Save()
                                      RaiseEvent LookChanged()
                                  End Sub
        Dim theme_ As New Choices(s.Theme, Tr("Like Windows"), Tr("Light"), Tr("Dark"))
        AddHandler theme_.Changed, Sub(i)
                                       s.Theme = i
                                       s.Save()
                                       RaiseEvent LookChanged()
                                   End Sub
        Dim look_ As New Card(New TextLine(Tr("Look"), Theme.Section), Labeled(Tr("Language"), lang_), Labeled(Tr("Colours"), theme_))

        Dim status As New TextLine("", Theme.Bold), notes As New TextLine("", Theme.Small, True)
        Dim check_ As New FlatButton(Tr("Check now")), update_ As New FlatButton(Tr("Update now"), Look.Primary), page_ As New FlatButton(Tr("What is new"))
        Dim auto_ As New Tick(Tr("Look for a new version when FileRevive starts"), s.CheckUpdates)
        Dim buttons As New Row(Nothing, check_, update_, page_)
        _updateCard = New Card(New TextLine(Tr("Updates"), Theme.Section), status, notes, Stack.Spaced(buttons, 4), auto_)
        Dim showUpdate = Sub(text_ As String, color_ As Color)
                             Dim info = Updater.Available
                             status.Say(If(text_ <> "", text_, If(info Is Nothing, Tr("Version {0}", Updater.CurrentVersion().ToString()), Tr("Version {0} is available.", info.Version.ToString()))), color_)
                             notes.Say(If(info Is Nothing, "", info.Notes))
                             _updateCard.Show_(notes, info IsNot Nothing AndAlso info.Notes <> "")
                             update_.Visible = info IsNot Nothing
                             page_.Visible = info IsNot Nothing
                             buttons.PerformLayout()
                             Arrange()
                         End Sub
        AddHandler auto_.Changed, Sub()
                                      s.CheckUpdates = auto_.Checked
                                      s.Save()
                                  End Sub
        AddHandler page_.Click, Sub() Shell.OpenLink(Updater.Available?.PageUrl)
        AddHandler check_.Click, Async Sub()
                                     check_.Enabled = False
                                     showUpdate(Tr("Looking..."), Color.Empty)
                                     Try
                                         Dim info = Await Updater.GetLatestAsync()
                                         Updater.Available = If(UpdateLogic.IsNewer(info.Version, Updater.CurrentVersion()), info, Nothing)
                                         showUpdate(If(Updater.Available Is Nothing, Tr("You have the newest version, {0}.", Updater.CurrentVersion().ToString()), ""), If(Updater.Available Is Nothing, Theme.Good, Theme.Accent))
                                     Catch ex As Exception
                                         Log.Write("Update check failed", ex)
                                         showUpdate(Tr("GitHub could not be reached. Try again later."), Theme.Warn)
                                     End Try
                                     If Not IsDisposed Then check_.Enabled = True
                                 End Sub
        AddHandler update_.Click, Async Sub()
                                      Dim info = Updater.Available
                                      If info Is Nothing Then Return
                                      update_.Enabled = False : check_.Enabled = False
                                      _updating = True
                                      Try
                                          Dim progress As New Progress(Of Integer)(Sub(p) status.Say(If(p >= 100, Tr("Checking the download..."), Tr("Downloading... {0}%", p)), Theme.Accent))
                                          Dim folder = Await Task.Run(Function() Updater.DownloadAsync(info, progress))
                                          status.Say(Tr("Ready. FileRevive closes and starts again."), Theme.Good)
                                          _updating = False
                                          RaiseEvent UpdateReady(folder)
                                      Catch ex As Exception
                                          Log.Write("Update failed", ex)
                                          showUpdate(Tr("The update did not work: {0}", ex.Message), Theme.Danger)
                                      Finally
                                          _updating = False
                                          If Not IsDisposed Then update_.Enabled = True : check_.Enabled = True
                                      End Try
                                  End Sub
        update_.Visible = False
        page_.Visible = False
        If Updater.Available IsNot Nothing Then
            _updateCard.Tint = Theme.Gold
            Content.AddAll(_updateCard, look_)
        Else
            Content.AddAll(look_, _updateCard)
        End If
        showUpdate("", If(Updater.Available Is Nothing, Color.Empty, Theme.Accent))

        Dim log_ As New FlatButton(Tr("Copy the log"))
        AddHandler log_.Click, Sub()
                                   Try
                                       Clipboard.SetText(Log.ForReport())
                                       log_.Text = Tr("Copied") : log_.Invalidate()
                                   Catch ex As Runtime.InteropServices.ExternalException
                                   End Try
                               End Sub
        Content.AddAll(New Card(New TextLine(Tr("If something goes wrong"), Theme.Section), New TextLine(Tr("The log has errors and counts, never the names of your files."), Nothing, True), New Row(Nothing, log_)))
        Arrange()
    End Sub
End Class
