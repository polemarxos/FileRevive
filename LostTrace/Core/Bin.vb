''' <summary>Numbers out of byte arrays. Reading past the end gives 0 instead of an exception: damaged data is normal here.</summary>
Public Module Bin
    Public Function U16(b As Byte(), i As Integer) As Integer
        If i < 0 OrElse i + 2 > b.Length Then Return 0
        Return CInt(b(i)) Or (CInt(b(i + 1)) << 8)
    End Function
    Public Function U32(b As Byte(), i As Integer) As Long
        If i < 0 OrElse i + 4 > b.Length Then Return 0
        Return CLng(b(i)) Or (CLng(b(i + 1)) << 8) Or (CLng(b(i + 2)) << 16) Or (CLng(b(i + 3)) << 24)
    End Function
    Public Function I64(b As Byte(), i As Integer) As Long
        If i < 0 OrElse i + 8 > b.Length Then Return 0
        Return U32(b, i) Or (U32(b, i + 4) << 32)
    End Function
    Public Function B16(b As Byte(), i As Integer) As Integer
        If i < 0 OrElse i + 2 > b.Length Then Return 0
        Return (CInt(b(i)) << 8) Or CInt(b(i + 1))
    End Function
    Public Function B32(b As Byte(), i As Integer) As Long
        If i < 0 OrElse i + 4 > b.Length Then Return 0
        Return (CLng(b(i)) << 24) Or (CLng(b(i + 1)) << 16) Or (CLng(b(i + 2)) << 8) Or CLng(b(i + 3))
    End Function
    Public Function B64(b As Byte(), i As Integer) As Long
        If i < 0 OrElse i + 8 > b.Length Then Return 0
        Return (B32(b, i) << 32) Or B32(b, i + 4)
    End Function
    ''' <summary>Is the ASCII text at this place?</summary>
    Public Function Has(b As Byte(), i As Integer, text As String) As Boolean
        If i < 0 OrElse i + text.Length > b.Length Then Return False
        For k = 0 To text.Length - 1
            If b(i + k) <> AscW(text(k)) Then Return False
        Next
        Return True
    End Function
    Public Function HasBytes(b As Byte(), i As Integer, ParamArray what As Byte()) As Boolean
        If i < 0 OrElse i + what.Length > b.Length Then Return False
        For k = 0 To what.Length - 1
            If b(i + k) <> what(k) Then Return False
        Next
        Return True
    End Function
    Public Function Ascii(b As Byte(), i As Integer, n As Integer) As String
        If i < 0 OrElse n <= 0 OrElse i + n > b.Length Then Return ""
        Return Text.Encoding.Latin1.GetString(b, i, n)
    End Function
    Public Function IsZero(b As Byte(), Optional n As Integer = -1) As Boolean
        If n < 0 Then n = b.Length
        Return Not b.AsSpan(0, n).ContainsAnyExcept(CByte(0))
    End Function
    Public Function FileTime(v As Long) As Date?
        ' 1980 to 2100: anything else is damage
        If v < 119600064000000000L OrElse v > 157766880000000000L Then Return Nothing
        Return Date.FromFileTimeUtc(v)
    End Function
End Module
