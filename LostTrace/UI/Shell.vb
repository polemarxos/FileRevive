Imports System.Diagnostics
Imports System.IO
Imports System.Windows.Forms

''' <summary>Small things Windows does for us.</summary>
Public Module Shell

    Public Function PickFolder(owner As IWin32Window, title As String, Optional start As String = "") As String
        Using d As New FolderBrowserDialog With {.Description = title, .UseDescriptionForTitle = True, .ShowNewFolderButton = True}
            If start <> "" AndAlso Directory.Exists(start) Then d.InitialDirectory = start
            Return If(d.ShowDialog(owner) = DialogResult.OK, d.SelectedPath, "")
        End Using
    End Function

    Public Function PickImage(owner As IWin32Window) As String
        Using d As New OpenFileDialog With {.Title = Tr("Open a disk copy"), .Filter = Tr("Disk copies") & "|*.img;*.dd;*.raw;*.bin;*.001;*.iso|" & Tr("All files") & "|*.*"}
            Return If(d.ShowDialog(owner) = DialogResult.OK, d.FileName, "")
        End Using
    End Function

    Public Function PickSave(owner As IWin32Window, name As String) As String
        Using d As New SaveFileDialog With {.Title = Tr("Save the disk copy as"), .Filter = Tr("Disk copies") & "|*.img", .FileName = name, .DefaultExt = "img"}
            Return If(d.ShowDialog(owner) = DialogResult.OK, d.FileName, "")
        End Using
    End Function

    ''' <summary>Opens Explorer with the file or folder selected.</summary>
    Public Sub Reveal(path_ As String)
        Run("explorer.exe", "/select,""" & path_ & """")
    End Sub

    ''' <summary>
    ''' Shows a folder or a drive in Explorer. Windows gets the path itself, not a command line for explorer.exe:
    ''' that one misreads a quoted "X:\" and then shows its start folder instead.
    ''' </summary>
    Public Sub OpenFolder(path_ As String)
        OpenLink(path_)
    End Sub

    Public Sub OpenLink(url As String)
        Try
            Process.Start(New ProcessStartInfo(url) With {.UseShellExecute = True})
        Catch ex As Exception
            Log.Write("Could not open " & url, ex)
        End Try
    End Sub

    Private Sub Run(exe As String, arguments As String)
        Try
            Process.Start(New ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), exe), arguments) With {.UseShellExecute = False})
        Catch ex As Exception
            Log.Write("Could not start " & exe, ex)
        End Try
    End Sub
End Module
