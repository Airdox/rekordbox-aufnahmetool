Set WshShell = CreateObject("WScript.Shell")
strCurDir = WshShell.CurrentDirectory
strScript = strCurDir & "\src\Start-DjStudioGui.ps1"
strCommand = "pwsh.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File """ & strScript & """"
WshShell.Run strCommand, 0, False
Set WshShell = Nothing
