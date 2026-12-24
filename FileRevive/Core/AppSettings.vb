Option Strict On

Imports System.IO
Imports System.Text.Json

Public Class AppSettings
    Public Property Language As String = ""
    ''' <summary>0 = like Windows, 1 = light, 2 = dark.</summary>
    Public Property Theme As Integer = 0
    Public Property CheckUpdates As Boolean = True
    Public Property KeepFolders As Boolean = True
    Public Property HideSystem As Boolean = True
    Public Property HideLost As Boolean = True

    Private Shared _current As AppSettings
    ''' <summary>The tests and the screenshots use their own folder.</summary>
    Public Shared Property DataFolder As String = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FileRevive")

    Public Shared ReadOnly Property Current As AppSettings
        Get
            If _current Is Nothing Then _current = Load()
            Return _current
        End Get
    End Property

    Private Shared Function Load() As AppSettings
        Try
            Dim f = Path.Combine(DataFolder, "settings.json")
            If File.Exists(f) Then Return If(JsonSerializer.Deserialize(Of AppSettings)(File.ReadAllText(f)), New AppSettings())
        Catch ex As Exception
            Log.Write("Could not read the settings, using the defaults", ex)
        End Try
        Return New AppSettings()
    End Function

    Public Sub Save()
        Try
            Directory.CreateDirectory(DataFolder)
            Dim f = Path.Combine(DataFolder, "settings.json")
            File.WriteAllText(f & ".new", JsonSerializer.Serialize(Me, New JsonSerializerOptions With {.WriteIndented = True}))
            File.Move(f & ".new", f, overwrite:=True)
        Catch ex As Exception
            Log.Write("Could not save the settings", ex)
        End Try
    End Sub
End Class
