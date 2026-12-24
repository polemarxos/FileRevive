Imports System.Collections.Generic

Public Enum Match
    Unknown
    Yes
    No
End Enum

''' <summary>Do the first bytes of a file fit its ending? Shows whether the place still holds the old contents.</summary>
Public Module Signatures
    Public Function Matches(ext As String, b As Byte()) As Match
        If b.Length < 8 Then Return Match.Unknown
        Dim ok As Boolean
        Select Case ext
            Case "jpg", "jpeg", "jfif" : ok = HasBytes(b, 0, &HFF, &HD8, &HFF)
            Case "png" : ok = HasBytes(b, 0, &H89, &H50, &H4E, &H47)
            Case "gif" : ok = Has(b, 0, "GIF8")
            Case "bmp" : ok = Has(b, 0, "BM")
            Case "webp", "avi", "wav" : ok = Has(b, 0, "RIFF") OrElse Has(b, 0, "RF64")
            Case "tif", "tiff", "cr2", "nef", "arw", "dng", "pef", "srw" : ok = HasBytes(b, 0, &H49, &H49) OrElse HasBytes(b, 0, &H4D, &H4D)
            Case "psd" : ok = Has(b, 0, "8BPS")
            Case "heic", "heif", "avif", "cr3", "m4a", "m4v", "3gp", "m4b" : ok = Has(b, 4, "ftyp")
            Case "mp4", "mov" : ok = Has(b, 4, "ftyp") OrElse Has(b, 4, "moov") OrElse Has(b, 4, "mdat") OrElse Has(b, 4, "wide") OrElse Has(b, 4, "free") OrElse Has(b, 4, "skip")
            Case "mkv", "webm" : ok = HasBytes(b, 0, &H1A, &H45, &HDF, &HA3)
            Case "wmv", "wma", "asf" : ok = HasBytes(b, 0, &H30, &H26, &HB2, &H75)
            Case "flac" : ok = Has(b, 0, "fLaC") OrElse Has(b, 0, "ID3")
            Case "ogg", "opus", "oga" : ok = Has(b, 0, "OggS")
            Case "mp3" : ok = Has(b, 0, "ID3") OrElse (b(0) = &HFF AndAlso (b(1) And &HE0) = &HE0) OrElse Has(b, 0, "RIFF")
            Case "pdf"
                For i = 0 To Math.Min(1020, b.Length - 5)
                    If Has(b, i, "%PDF-") Then
                        ok = True
                        Exit For
                    End If
                Next
            Case "zip", "docx", "xlsx", "pptx", "odt", "ods", "odp", "epub", "apk", "jar", "xlsm", "docm" : ok = HasBytes(b, 0, &H50, &H4B) OrElse HasBytes(b, 0, &HD0, &HCF, &H11, &HE0)
            Case "xls", "ppt", "doc" : ok = HasBytes(b, 0, &HD0, &HCF, &H11, &HE0) OrElse HasBytes(b, 0, &H50, &H4B) OrElse Has(b, 0, "{\rtf")      ' short names cut "xlsx" to "xls"
            Case "msg", "vsd", "msi" : ok = HasBytes(b, 0, &HD0, &HCF, &H11, &HE0)
            Case "rar" : ok = Has(b, 0, "Rar!")
            Case "7z" : ok = HasBytes(b, 0, &H37, &H7A, &HBC, &HAF)
            Case "gz" : ok = HasBytes(b, 0, &H1F, &H8B)
            Case "exe", "dll", "sys" : ok = Has(b, 0, "MZ")
            Case "pst", "ost" : ok = Has(b, 0, "!BDN")
            Case "sqlite" : ok = Has(b, 0, "SQLite format 3")
            Case Else : Return Match.Unknown
        End Select
        Return If(ok, Match.Yes, Match.No)
    End Function

    ''' <summary>Reads a little of a file and improves what is said about its state.</summary>
    Public Sub Check(f As FoundFile)
        If f.State = State.Lost OrElse f.Size = 0 OrElse f.Encrypted Then Return
        Dim head = f.Head(4096)
        If f.Resident Is Nothing AndAlso IsZero(head) Then
            ' some files really start with zeros: look in the middle and near the end too
            Dim empty = True
            If Matches(f.Ext, head) = Match.Unknown Then
                Dim b(4095) As Byte
                Using s = f.Open()
                    For Each at In {f.Size \ 3, f.Size \ 2, f.Size * 9 \ 10}
                        s.Position = at
                        Dim n = s.Read(b, 0, b.Length)
                        If n > 0 AndAlso Not IsZero(b, n) Then empty = False
                    Next
                End Using
            End If
            If empty Then
                f.State = State.Lost
                f.Erased = True
                Return
            End If
        End If
        Select Case Matches(f.Ext, head)
            Case Match.Yes : If f.State = State.Good Then f.State = State.Excellent
            Case Match.No
                If f.State = State.Excellent AndAlso (f.Resident IsNot Nothing OrElse f.Method = Method.Snapshot) Then Return      ' it was like that
                f.State = State.Lost
                f.Reused = 1
        End Select
    End Sub
End Module
