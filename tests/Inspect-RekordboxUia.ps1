Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes

# Get the rekordbox window handle using Python or EnumDesktopWindows
$pyScript = "import ctypes, ctypes.wintypes as wt; u = ctypes.windll.user32; h_def = u.OpenDesktopW('Default', 0, False, 0x01FF); res = [];
def cb(h, l):
    buf = ctypes.create_unicode_buffer(512); u.GetWindowTextW(h, buf, 512)
    if buf.value == 'rekordbox': res.append(h)
    return True
W = ctypes.WINFUNCTYPE(ctypes.c_bool, wt.HWND, wt.LPARAM)
u.EnumDesktopWindows(h_def, W(cb), 0); u.CloseDesktop(h_def)
print(hex(res[0]) if res else '0')"

$hwndHex = python -c $pyScript
Write-Host "Python found rekordbox HWND: $hwndHex"

$hwnd = [IntPtr][Convert]::ToInt64($hwndHex, 16)
$rbElement = [System.Windows.Automation.AutomationElement]::FromHandle($hwnd)

$cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text)
$texts = $rbElement.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)
Write-Host "Total Text elements: $($texts.Count)"

$idx = 0
foreach ($t in $texts) {
    $rect = $t.Current.BoundingRectangle
    $name = $t.Current.Name
    $id = $t.Current.AutomationId
    Write-Host ("[{0,3}] Rect=({1,4:F0},{2,4:F0} {3,4:F0}x{4,3:F0}) | Id='{5}' | Name='{6}'" -f $idx, $rect.X, $rect.Y, $rect.Width, $rect.Height, $id, $name)
    $idx++
}
