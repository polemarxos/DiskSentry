Imports System.Collections.Generic
Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.Windows.Forms
Imports Microsoft.Win32

Namespace DiskSentry

    Public Enum ThemeMode
        FollowSystem = 0
        Light = 1
        Dark = 2
    End Enum

    Public Enum ButtonKind
        Primary
        Success
        Danger
        Neutral
        DangerOutline
        Header
    End Enum

    ''' <summary>Light/dark palette plus helpers that (re)apply it to a whole control tree.</summary>
    Public Module UiTheme

        Private Declare Unicode Function SetWindowTheme Lib "uxtheme" (hWnd As IntPtr, pszSubAppName As String, pszSubIdList As String) As Integer
        Private Declare Function DwmSetWindowAttribute Lib "dwmapi" (hwnd As IntPtr, dwAttribute As Integer, ByRef pvAttribute As Integer, cbAttribute As Integer) As Integer

        Private _dark As Boolean = False
        Private _appIcon As Icon

        Public ReadOnly Property IsDark As Boolean
            Get
                Return _dark
            End Get
        End Property

        Private Function Pick(light As Color, dark As Color) As Color
            Return If(_dark, dark, light)
        End Function

        ' ---------- palette ----------
        Public ReadOnly Property Accent As Color
            Get
                Return Pick(Color.FromArgb(37, 99, 235), Color.FromArgb(59, 130, 246))
            End Get
        End Property
        Public ReadOnly Property Green As Color
            Get
                Return Pick(Color.FromArgb(22, 163, 74), Color.FromArgb(34, 160, 80))
            End Get
        End Property
        Public ReadOnly Property Red As Color
            Get
                Return Pick(Color.FromArgb(220, 38, 38), Color.FromArgb(225, 60, 60))
            End Get
        End Property
        Public ReadOnly Property HeaderDark As Color
            Get
                Return Pick(Color.FromArgb(17, 24, 39), Color.FromArgb(8, 12, 20))
            End Get
        End Property
        Public ReadOnly Property PageBg As Color
            Get
                Return Pick(Color.FromArgb(243, 244, 246), Color.FromArgb(17, 24, 39))
            End Get
        End Property
        Public ReadOnly Property CardBg As Color
            Get
                Return Pick(Color.White, Color.FromArgb(31, 41, 55))
            End Get
        End Property
        Public ReadOnly Property InputBg As Color
            Get
                Return Pick(Color.White, Color.FromArgb(45, 56, 74))
            End Get
        End Property
        Public ReadOnly Property HeaderBg As Color
            Get
                Return Pick(Color.FromArgb(249, 250, 251), Color.FromArgb(38, 48, 64))
            End Get
        End Property
        Public ReadOnly Property RowBg As Color
            Get
                Return Pick(Color.White, Color.FromArgb(31, 41, 55))
            End Get
        End Property
        Public ReadOnly Property RowAlt As Color
            Get
                Return Pick(Color.FromArgb(250, 250, 252), Color.FromArgb(35, 46, 62))
            End Get
        End Property
        Public ReadOnly Property SelectionBg As Color
            Get
                Return Pick(Color.FromArgb(219, 234, 254), Color.FromArgb(30, 58, 110))
            End Get
        End Property
        Public ReadOnly Property TextPrimary As Color
            Get
                Return Pick(Color.FromArgb(31, 41, 55), Color.FromArgb(229, 231, 235))
            End Get
        End Property
        Public ReadOnly Property TextMuted As Color
            Get
                Return Pick(Color.FromArgb(107, 114, 128), Color.FromArgb(156, 163, 175))
            End Get
        End Property
        Public ReadOnly Property Border As Color
            Get
                Return Pick(Color.FromArgb(229, 231, 235), Color.FromArgb(55, 65, 81))
            End Get
        End Property
        Public ReadOnly Property Warn As Color
            Get
                Return Pick(Color.FromArgb(180, 83, 9), Color.FromArgb(251, 191, 36))
            End Get
        End Property
        Public ReadOnly Property MixedBadgeBack As Color
            Get
                Return Pick(Color.FromArgb(254, 243, 199), Color.FromArgb(113, 63, 18))
            End Get
        End Property
        Public ReadOnly Property MixedBadgeFore As Color
            Get
                Return Pick(Color.FromArgb(146, 64, 14), Color.FromArgb(252, 211, 77))
            End Get
        End Property
        Public ReadOnly Property AllowBadgeBack As Color
            Get
                Return Pick(Color.FromArgb(220, 252, 231), Color.FromArgb(20, 83, 45))
            End Get
        End Property
        Public ReadOnly Property AllowBadgeFore As Color
            Get
                Return Pick(Color.FromArgb(22, 101, 52), Color.FromArgb(134, 239, 172))
            End Get
        End Property
        Public ReadOnly Property BlockBadgeBack As Color
            Get
                Return Pick(Color.FromArgb(254, 226, 226), Color.FromArgb(127, 29, 29))
            End Get
        End Property
        Public ReadOnly Property BlockBadgeFore As Color
            Get
                Return Pick(Color.FromArgb(153, 27, 27), Color.FromArgb(252, 165, 165))
            End Get
        End Property

        ' ---------- mode ----------
        Public Sub SetMode(mode As ThemeMode)
            Select Case mode
                Case ThemeMode.Dark : _dark = True
                Case ThemeMode.Light : _dark = False
                Case Else : _dark = SystemPrefersDark()
            End Select
        End Sub

        Private Function SystemPrefersDark() As Boolean
            Try
                Using k = Registry.CurrentUser.OpenSubKey("Software\Microsoft\Windows\CurrentVersion\Themes\Personalize")
                    If k IsNot Nothing Then
                        Dim v = k.GetValue("AppsUseLightTheme")
                        If v IsNot Nothing Then Return Convert.ToInt32(v) = 0
                    End If
                End Using
            Catch
            End Try
            Return False
        End Function

        ' ---------- misc helpers ----------
        Private ReadOnly _trayIcons As New Dictionary(Of String, Icon)(StringComparer.OrdinalIgnoreCase)

        ''' <summary>
        ''' Tray icon in the exact small-icon size of this screen (16 px at 100 %, 20 at 125 %, 24 at 150 %...).
        ''' resourceName: "app.ico" (firewall on), "tray-off.ico" (firewall off) or "tray-alert.ico" (a popup is waiting), "tray-update.ico" (update available). "tray-update.ico" (update available).
        ''' </summary>
        Public Function TrayIcon(Optional resourceName As String = "app.ico") As Icon
            Dim ic As Icon = Nothing
            If _trayIcons.TryGetValue(resourceName, ic) Then Return ic
            Try
                Using s = GetType(UiTheme).Assembly.GetManifestResourceStream(resourceName)
                    If s IsNot Nothing Then ic = New Icon(s, SystemInformation.SmallIconSize)
                End Using
            Catch ex As Exception
                Log.Write("Could not load tray icon " & resourceName, ex)
            End Try
            If ic Is Nothing Then ic = AppIcon()
            _trayIcons(resourceName) = ic
            Return ic
        End Function

        Public Function AppIcon() As Icon
            If _appIcon Is Nothing Then
                ' the embedded .ico has every size, so the taskbar, Alt+Tab and title bar each get a sharp image of the
                ' chosen design (ExtractAssociatedIcon gives a single 32 px copy that Windows shrinks or swaps)
                Try
                    Using s = GetType(UiTheme).Assembly.GetManifestResourceStream("app.ico")
                        If s IsNot Nothing Then _appIcon = New Icon(s)
                    End Using
                Catch
                End Try
                If _appIcon Is Nothing Then
                    Try
                        _appIcon = Icon.ExtractAssociatedIcon(Environment.ProcessPath)
                    Catch
                    End Try
                End If
                If _appIcon Is Nothing Then _appIcon = SystemIcons.Shield
            End If
            Return _appIcon
        End Function

        ' Keeps a (possibly DPI-scaled) dialog inside the working area of its screen.
        Public Sub FitToScreen(f As Form)
            Try
                Dim wa As Rectangle = Screen.FromControl(f).WorkingArea
                If f.Height > wa.Height - 20 Then f.Height = wa.Height - 20
                If f.Width > wa.Width - 20 Then f.Width = wa.Width - 20
                If f.Bottom > wa.Bottom Then f.Top = Math.Max(wa.Top, wa.Bottom - f.Height)
                If f.Right > wa.Right Then f.Left = Math.Max(wa.Left, wa.Right - f.Width)
                If f.Left < wa.Left Then f.Left = wa.Left
                If f.Top < wa.Top Then f.Top = wa.Top
            Catch
            End Try
        End Sub

        Public Function Px(c As Control, value As Integer) As Integer
            Return CInt(value * c.DeviceDpi / 96.0)
        End Function

        Public Function FormatBytes(n As Long) As String
            If n < 1024 Then Return n & " B"
            Dim units = New String() {"KB", "MB", "GB", "TB"}
            Dim v As Double = n
            Dim i As Integer = -1
            Do
                v /= 1024.0
                i += 1
            Loop While v >= 1024.0 AndAlso i < units.Length - 1
            Return v.ToString(If(v >= 100, "0", If(v >= 10, "0.0", "0.00"))) & " " & units(i)
        End Function

        Public Function RoundedRect(r As Rectangle, radius As Integer) As GraphicsPath
            Dim d As Integer = radius * 2
            Dim p As New GraphicsPath()
            p.AddArc(r.X, r.Y, d, d, 180, 90)
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90)
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90)
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90)
            p.CloseFigure()
            Return p
        End Function

        ' ---------- buttons ----------
        Public Sub StyleButton(b As Button, kind As ButtonKind)
            b.Tag = kind
            Dim back As Color = Accent
            Dim fore As Color = Color.White
            Dim outlined As Boolean = False
            Select Case kind
                Case ButtonKind.Primary : back = Accent
                Case ButtonKind.Success : back = Green
                Case ButtonKind.Danger : back = Red
                Case ButtonKind.Neutral
                    back = CardBg : fore = TextPrimary : outlined = True
                Case ButtonKind.DangerOutline
                    back = CardBg : fore = Red : outlined = True
                Case ButtonKind.Header
                    back = Color.FromArgb(55, 65, 81)
            End Select
            b.UseVisualStyleBackColor = False
            b.FlatStyle = FlatStyle.Flat
            b.BackColor = back
            b.ForeColor = fore
            b.FlatAppearance.BorderSize = If(outlined, 1, 0)
            b.FlatAppearance.BorderColor = Border
            b.FlatAppearance.MouseOverBackColor = If(outlined, SelectionBg, ControlPaint.Dark(back, 0.08F))
            b.FlatAppearance.MouseDownBackColor = If(outlined, Border, ControlPaint.Dark(back, 0.15F))
            b.Cursor = Cursors.Hand
            b.Font = New Font("Segoe UI Semibold", 9.0F)
            If b.Height < 30 Then b.Height = 34
        End Sub

        ' ---------- apply to a control tree ----------
        Public Sub Apply(root As Control)
            ApplyOne(root)
            For Each child As Control In root.Controls
                Apply(child)
            Next
            If TypeOf root Is Form Then ApplyTitleBar(DirectCast(root, Form))
        End Sub

        Private Sub ApplyOne(c As Control)
            Dim role As String = TryCast(c.Tag, String)

            If TypeOf c Is Button Then
                If TypeOf c.Tag Is ButtonKind Then StyleButton(DirectCast(c, Button), CType(c.Tag, ButtonKind))
                Return
            End If
            If role = "keep" Then
                c.Invalidate()
                Return
            End If

            If TypeOf c Is Form Then
                c.BackColor = If(role = "card", CardBg, PageBg)
                c.ForeColor = TextPrimary
            ElseIf TypeOf c Is StatusStrip Then
                Dim ss = DirectCast(c, StatusStrip)
                ss.BackColor = CardBg
                For Each it As ToolStripItem In ss.Items
                    it.ForeColor = TextMuted
                Next
            ElseIf TypeOf c Is ListView Then
                c.BackColor = CardBg
                c.ForeColor = TextPrimary
                HookNative(c)
            ElseIf TypeOf c Is TextBox OrElse TypeOf c Is ComboBox OrElse TypeOf c Is NumericUpDown OrElse TypeOf c Is ListBox Then
                c.BackColor = InputBg
                c.ForeColor = TextPrimary
                HookNative(c)
            ElseIf TypeOf c Is CheckBox OrElse TypeOf c Is RadioButton Then
                c.ForeColor = RoleColor(role)
            ElseIf TypeOf c Is LinkLabel Then
                ' the default link blue is almost invisible on the dark theme
                Dim lnk = DirectCast(c, LinkLabel)
                lnk.LinkColor = Pick(Color.FromArgb(37, 99, 235), Color.FromArgb(96, 165, 250))
                lnk.ActiveLinkColor = Pick(Color.FromArgb(29, 78, 216), Color.FromArgb(147, 197, 253))
                lnk.VisitedLinkColor = lnk.LinkColor
            ElseIf TypeOf c Is Label Then
                If role = "warn" Then
                    c.BackColor = BlockBadgeBack
                    c.ForeColor = BlockBadgeFore
                Else
                    c.ForeColor = RoleColor(role)
                End If
            ElseIf TypeOf c Is Panel Then
                Select Case role
                    Case "header" : c.BackColor = HeaderDark
                    Case "card" : c.BackColor = CardBg
                    Case Else : c.BackColor = PageBg
                End Select
                c.ForeColor = TextPrimary
                If DirectCast(c, Panel).AutoScroll Then HookNative(c)
            End If
            c.Invalidate()
        End Sub

        Private Function RoleColor(role As String) As Color
            Select Case role
                Case "muted" : Return TextMuted
                Case "allow" : Return AllowBadgeFore
                Case "block" : Return BlockBadgeFore
                Case Else : Return TextPrimary
            End Select
        End Function

        ' ---------- native (scrollbars, combo boxes) ----------
        Private Sub HookNative(c As Control)
            RemoveHandler c.HandleCreated, AddressOf OnHandleCreated
            AddHandler c.HandleCreated, AddressOf OnHandleCreated
            If c.IsHandleCreated Then ApplyNative(c)
        End Sub

        Private Sub OnHandleCreated(sender As Object, e As EventArgs)
            ApplyNative(DirectCast(sender, Control))
        End Sub

        Private Sub ApplyNative(c As Control)
            Try
                If _dark Then
                    ' ItemsView is the dark look of Explorer's file list (Explorer would draw column lines down the empty area)
                    Dim theme As String = If(TypeOf c Is ComboBox OrElse TypeOf c Is TextBox, "DarkMode_CFD", If(TypeOf c Is ListView, "DarkMode_ItemsView", "DarkMode_Explorer"))
                    SetWindowTheme(c.Handle, theme, Nothing)
                Else
                    SetWindowTheme(c.Handle, Nothing, Nothing)
                End If
            Catch
            End Try
        End Sub

        Private Sub ApplyTitleBar(f As Form)
            RemoveHandler f.HandleCreated, AddressOf OnFormHandleCreated
            AddHandler f.HandleCreated, AddressOf OnFormHandleCreated
            If f.IsHandleCreated Then SetTitleBar(f)
        End Sub

        Private Sub OnFormHandleCreated(sender As Object, e As EventArgs)
            SetTitleBar(DirectCast(sender, Form))
        End Sub

        Private Sub SetTitleBar(f As Form)
            Try
                Dim v As Integer = If(_dark, 1, 0)
                DwmSetWindowAttribute(f.Handle, 20, v, 4)   ' DWMWA_USE_IMMERSIVE_DARK_MODE
            Catch
            End Try
        End Sub

        ' ---------- context menus ----------
        Public Sub ApplyMenu(menu As ContextMenuStrip)
            If menu Is Nothing Then Return
            menu.Renderer = New ToolStripProfessionalRenderer(New ThemeColorTable())
            menu.BackColor = CardBg
            menu.ForeColor = TextPrimary
            For Each it As ToolStripItem In menu.Items
                it.BackColor = CardBg
                it.ForeColor = TextPrimary
            Next
        End Sub
    End Module

    Public Class ThemeColorTable
        Inherits ProfessionalColorTable

        Public Overrides ReadOnly Property ToolStripDropDownBackground As Color
            Get
                Return UiTheme.CardBg
            End Get
        End Property
        Public Overrides ReadOnly Property ImageMarginGradientBegin As Color
            Get
                Return UiTheme.CardBg
            End Get
        End Property
        Public Overrides ReadOnly Property ImageMarginGradientMiddle As Color
            Get
                Return UiTheme.CardBg
            End Get
        End Property
        Public Overrides ReadOnly Property ImageMarginGradientEnd As Color
            Get
                Return UiTheme.CardBg
            End Get
        End Property
        Public Overrides ReadOnly Property MenuBorder As Color
            Get
                Return UiTheme.Border
            End Get
        End Property
        Public Overrides ReadOnly Property MenuItemBorder As Color
            Get
                Return UiTheme.SelectionBg
            End Get
        End Property
        Public Overrides ReadOnly Property MenuItemSelected As Color
            Get
                Return UiTheme.SelectionBg
            End Get
        End Property
        Public Overrides ReadOnly Property MenuItemSelectedGradientBegin As Color
            Get
                Return UiTheme.SelectionBg
            End Get
        End Property
        Public Overrides ReadOnly Property MenuItemSelectedGradientEnd As Color
            Get
                Return UiTheme.SelectionBg
            End Get
        End Property
        Public Overrides ReadOnly Property SeparatorDark As Color
            Get
                Return UiTheme.Border
            End Get
        End Property
        Public Overrides ReadOnly Property SeparatorLight As Color
            Get
                Return UiTheme.Border
            End Get
        End Property
    End Class
End Namespace
