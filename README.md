◆ Обе зависимости (System.Windows.Forms, System.Drawing) реально используются (MainForm : Form,
Label, MessageBox). Ниже инструкция по этой кодовой базе — без проверки сборкой (компилятор не
запускал).

Вариант 1 — csc.exe (то, что в шапке файла, ничего ставить не надо)

Сборка под .NET Framework 4.x, который уже есть в Windows. Работает и 32-, и 64-битный csc — сборка
AnyCPU, хук выживается из того же процесса.

Через cmd в папке проекта:
cd /d C:\Users\24367862\Documents\KeyboardRemap
"C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /t:winexe ^
/r:System.Windows.Forms.dll /r:System.Drawing.dll ^
/out:KeyboardRemap.new.exe KeyboardRemap.cs
(В 32-битном cmd путь Framework64 тоже работает; если нет — C:
\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe.)

Ключи:
/t:winexe — консоль не открывается (GUI-приложение). Без него появится чёрное окно.
/r:... — ссылки на WinForms/Drawing; обе нужны, иначе ошибки про Form/Label.
/out: — имя файла.

Замена работающего демона (важно): пока KeyboardRemap.exe запущен, компилятор не перезапишет его (
could not open ... being used by another process). Порядок:
taskkill /IM KeyboardRemap.exe /F
move /Y KeyboardRemap.exe KeyboardRemap.exe.bak
move /Y KeyboardRemap.new.exe KeyboardRemap.exe
start "" KeyboardRemap.exe
(или запустить keyboard-remap.bat).

Если процесс не запущен — можно писать сразу /out:KeyboardRemap.exe.

Вариант 2 — .NET Framework, Add-Type в PowerShell

Проще, когда нет желания вызывать csc напрямую. Создать build.ps1 и запускать powershell -NoProfile
-ExecutionPolicy Bypass -File build.ps1:
Set-Location "C:\Users\24367862\Documents\KeyboardRemap"
$src = Get-Content .\KeyboardRemap.cs -Raw
Add-Type -TypeDefinition $src -Language CSharp -OutputAssembly "KeyboardRemap.new.exe" -OutputType
WindowsApplication
Тот же .NET Framework, те же WinForms.

Вариант 3 — из Visual Studio / dotnet

Исходник самодостаточный (один файл, .NET Framework + WinForms). Быстрее всего — не проект, а файл:
File - New - Project - Console App (.NET Framework) — заменить код содержимым KeyboardRemap.cs —
Build. Для dotnet нужен .csproj с <TargetFramework>net48</TargetFramework> и <UseWindowsForms>
true</UseWindowsForms> (для SDK-style проекта) — но это лишнее, вариант 1 проще.

Проверка результата
tasklist /FI "IMAGENAME eq KeyboardRemap.exe"
type debug.log
debug.log должен получить новые строки hook thread id=... / [OK] Hook installed.

Автозапуск
Ярлык в Startup (make-shortcut.ps1) уже указывает на KeyboardRemap.exe в этой папке — после
пересборки и перезагрузки поднимется новый бинарник, ярлык пересоздавать не нужно.