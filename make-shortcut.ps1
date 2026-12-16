$exe = "C:\Users\24367862\Documents\KeyboardRemap\KeyboardRemap.exe"
$startup = "C:\Users\24367862\AppData\Roaming\Microsoft\Windows\Start Menu\Programs\Startup"
$shell = New-Object -ComObject WScript.Shell
$lnk = $shell.CreateShortcut((Join-Path $startup "KeyboardRemap.lnk"))
$lnk.TargetPath = $exe
$lnk.WorkingDirectory = "C:\Users\24367862\Documents\KeyboardRemap"
$lnk.Description = "Keyboard Remap Daemon"
$lnk.Save()
Write-Output "shortcut created"