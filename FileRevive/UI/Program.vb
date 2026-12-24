Imports System.IO
Imports System.Linq
Imports System.Runtime.InteropServices
Imports System.Threading
Imports System.Windows.Forms

Public Module Program

    <DllImport("user32.dll", CharSet:=CharSet.Unicode)>
    Private Function RegisterWindowMessage(name As String) As Integer
    End Function
    <DllImport("user32.dll")>
    Private Function PostMessage(hWnd As IntPtr, message As Integer, w As IntPtr, l As IntPtr) As Boolean
    End Function
    <DllImport("user32.dll")>
    Private Function AllowSetForegroundWindow(process As Integer) As Boolean
    End Function

    ''' <summary>Sent by a second start of the app: the first one shows its window.</summary>
    Public ReadOnly ShowMessage As Integer = RegisterWindowMessage("FileRevive_Show")

    <STAThread>
    Public Function Main(args As String()) As Integer
        Application.SetHighDpiMode(HighDpiMode.SystemAware)
        Application.EnableVisualStyles()
        Application.SetCompatibleTextRenderingDefault(False)
        ' hidden: checks the app by itself (used before every release)
        If args.Length >= 2 AndAlso args(0) = "--selftest" Then Return SelfTest.Run(args(1), args.Skip(2).ToArray())

        Dim first As Boolean
        Using single_ As New Mutex(True, "FileRevive_SingleInstance", first)
            If Not first Then
                AllowSetForegroundWindow(-1)
                PostMessage(New IntPtr(&HFFFF), ShowMessage, IntPtr.Zero, IntPtr.Zero)      ' to all windows; only ours knows it
                Return 0
            End If
            AddHandler Application.ThreadException, Sub(s, e) Unexpected(e.Exception)
            AddHandler AppDomain.CurrentDomain.UnhandledException, Sub(s, e) Log.Write("Unexpected error", TryCast(e.ExceptionObject, Exception), True)
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException)
            Lang.Init(AppSettings.Current.Language)
            Theme.Init(AppSettings.Current.Theme)
            Log.Write("Started FileRevive " & Updater.CurrentVersion().ToString())
            Dim form As New MainForm()
            If args.Length > 0 AndAlso File.Exists(args(0)) Then AddHandler form.Shown, Sub() form.OpenImage(args(0))
            If args.Contains("--updated") Then
                AddHandler form.Shown, Sub() form.BeginInvoke(Sub() AskDialog.Tell(form, Tr("FileRevive is updated"), Tr("You now have version {0}.", Updater.CurrentVersion().ToString())))
            ElseIf AppSettings.Current.CheckUpdates Then
                AddHandler form.Shown, Sub() Updater.CheckQuietly()
            End If
            Application.Run(form)
        End Using
        Return 0
    End Function

    Private _showing As Boolean
    Private Sub Unexpected(ex As Exception)
        Log.Write("Unexpected error", ex, True)
        If _showing Then Return
        _showing = True
        Try
            AskDialog.Tell(Form.ActiveForm, Tr("Something went wrong"), ex.Message & vbLf & Tr("Details are in the log (Settings, Copy the log)."))
        Finally
            _showing = False
        End Try
    End Sub
End Module
