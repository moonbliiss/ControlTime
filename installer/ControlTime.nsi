Unicode true
!include "MUI2.nsh"
!include "LogicLib.nsh"
!include "x64.nsh"
!include "WinVer.nsh"

Name "ControlTime"
!ifdef WIN7
  OutFile "..\artifacts\ControlTime-Setup-Win7.exe"
!else
  OutFile "..\artifacts\ControlTime-Setup-x64.exe"
!endif
InstallDir "$PROGRAMFILES64\ControlTime"
RequestExecutionLevel admin
SetCompressor /SOLID lzma
ShowInstDetails show
ShowUninstDetails show

!define MUI_ABORTWARNING
!define MUI_FINISHPAGE_RUN "$INSTDIR\app\ControlTime.exe"
!define MUI_FINISHPAGE_RUN_PARAMETERS "--setup"
!define MUI_FINISHPAGE_RUN_TEXT "Задать родительский пароль"
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "Russian"

Function .onInit
!ifdef WIN7
  ${IfNot} ${AtLeastBuild} 7601
    MessageBox MB_ICONSTOP "Требуется Windows 7 с пакетом обновления SP1 или новее." /SD IDOK
    SetErrorLevel 10
    Abort
  ${EndIf}
  ReadRegDWORD $0 HKLM "SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full" "Release"
  ${If} $0 < 528040
    MessageBox MB_ICONSTOP "Сначала установите Microsoft .NET Framework 4.8, затем снова запустите установщик ControlTime." /SD IDOK
    SetErrorLevel 11
    Abort
  ${EndIf}
!else
  ${IfNot} ${RunningX64}
    MessageBox MB_ICONSTOP "Для этой версии ControlTime требуется 64-разрядная Windows." /SD IDOK
    SetErrorLevel 10
    Abort
  ${EndIf}
!endif
  ${If} ${RunningX64}
    SetRegView 64
    StrCpy $INSTDIR "$PROGRAMFILES64\ControlTime"
  ${Else}
    StrCpy $INSTDIR "$PROGRAMFILES\ControlTime"
  ${EndIf}
  SetShellVarContext all
FunctionEnd

Function un.onInit
  ${If} ${RunningX64}
    SetRegView 64
  ${EndIf}
  SetShellVarContext all
FunctionEnd

!macro StopControlTime
  ExecWait '"$SYSDIR\sc.exe" stop ControlTime' $0
  ${If} $0 == 1060
  ${OrIf} $0 == 1062
    Return
  ${EndIf}
  ${If} $0 != 0
  ${AndIf} $0 != 1061
    Abort "Не удалось остановить службу ControlTime."
  ${EndIf}

  System::Call 'advapi32::OpenSCManagerW(p 0, p 0, i 1) p.r0'
  System::Call 'advapi32::OpenServiceW(p r0, w "ControlTime", i 4) p.r1'
  System::Alloc 28
  Pop $2
  StrCpy $3 0
  loop:
    System::Call 'advapi32::QueryServiceStatus(p r1, p r2) i.r4'
    ${If} $4 == 0
      Goto cleanup
    ${EndIf}
    System::Call '*$2(i, i.r5)'
    ${If} $5 == 1
      Goto cleanup
    ${EndIf}
    Sleep 500
    IntOp $3 $3 + 1
    ${If} $3 < 40
      Goto loop
    ${EndIf}
  cleanup:
    System::Free $2
    System::Call 'advapi32::CloseServiceHandle(p r1)'
    System::Call 'advapi32::CloseServiceHandle(p r0)'
    ${If} $4 == 0
    ${OrIf} $5 != 1
      Abort "Служба ControlTime не остановилась."
    ${EndIf}
!macroend

!macro CloseInstalledApplication
  IfFileExists "$INSTDIR\app\ControlTime.exe" 0 done
  System::Call 'kernel32::SetEnvironmentVariableW(w "CONTROLTIME_SETUP_TARGET", w "$INSTDIR\app\ControlTime.exe") i.r0'
  ${If} $0 == 0
    SetErrorLevel 23
    Abort "Не удалось подготовить обновление ControlTime."
  ${EndIf}

  ; Use the native PowerShell for the current OS, including Windows 7 x86.
  StrCpy $2 "$SYSDIR"
  ${If} ${RunningX64}
    StrCpy $2 "$WINDIR\Sysnative"
  ${EndIf}
  nsExec::ExecToStack /TIMEOUT=20000 '"$2\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -NonInteractive -Command "$$ErrorActionPreference = [System.Management.Automation.ActionPreference]::Stop; $$target = $$env:CONTROLTIME_SETUP_TARGET; $$name = [IO.Path]::GetFileNameWithoutExtension($$target); foreach ($$process in (Get-Process -Name $$name -ErrorAction SilentlyContinue)) { if ($$process.SessionId -eq 0 -or $$process.MainModule.FileName -ne $$target) { continue }; try { $$process.Kill() } catch { if (-not $$process.HasExited) { throw } }; if (-not $$process.WaitForExit(10000)) { exit 2 } }; exit 0"'
  Pop $0
  Pop $1
  System::Call 'kernel32::SetEnvironmentVariableW(w "CONTROLTIME_SETUP_TARGET", p 0)'
  ${If} $0 != "0"
    DetailPrint "$1"
    SetErrorLevel 23
    Abort "Не удалось закрыть установленное приложение ControlTime."
  ${EndIf}
  done:
!macroend

Function CloseApplication
  !insertmacro CloseInstalledApplication
FunctionEnd

Function un.CloseApplication
  !insertmacro CloseInstalledApplication
FunctionEnd

Function StopService
  !insertmacro StopControlTime
FunctionEnd

Function un.StopService
  !insertmacro StopControlTime
FunctionEnd

Section "ControlTime"
  Call CloseApplication
  Call StopService
  SetOutPath "$INSTDIR\app"
!ifdef WIN7
  File /r /x "*.pdb" "..\artifacts\win7\*"
!else
  File /r /x "*.pdb" "..\artifacts\windows\*"
!endif
  SetOutPath "$INSTDIR"

  ExecWait '"$SYSDIR\sc.exe" qc ControlTime' $0
  ${If} $0 == 1060
    ExecWait '"$SYSDIR\sc.exe" create ControlTime binPath= "\$\"$INSTDIR\app\ControlTime.exe\$\" --service" start= auto DisplayName= ControlTime' $0
  ${Else}
    ExecWait '"$SYSDIR\sc.exe" config ControlTime binPath= "\$\"$INSTDIR\app\ControlTime.exe\$\" --service" start= auto' $0
  ${EndIf}
  ${If} $0 != 0
    Abort "Не удалось зарегистрировать службу ControlTime."
  ${EndIf}
  ExecWait '"$SYSDIR\sc.exe" failure ControlTime reset= 86400 actions= restart/1000/restart/1000/restart/1000' $0
  ${If} $0 != 0
    Abort "Не удалось настроить восстановление службы ControlTime."
  ${EndIf}
  ExecWait '"$SYSDIR\sc.exe" start ControlTime' $0
  ${If} $0 != 0
    Abort "Не удалось запустить службу ControlTime."
  ${EndIf}

  WriteRegStr HKLM "Software\Microsoft\Windows\CurrentVersion\Run" "ControlTime" '"$INSTDIR\app\ControlTime.exe" --tray'
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  CreateShortCut "$SMPROGRAMS\ControlTime.lnk" "$INSTDIR\app\ControlTime.exe"
  WriteRegStr HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\ControlTime" "DisplayName" "ControlTime"
  WriteRegStr HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\ControlTime" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegDWORD HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\ControlTime" "NoModify" 1
  WriteRegDWORD HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\ControlTime" "NoRepair" 1
SectionEnd

Section "Uninstall"
  Call un.CloseApplication
  Call un.StopService
  ExecWait '"$SYSDIR\sc.exe" delete ControlTime' $0
  ${If} $0 != 0
  ${AndIf} $0 != 1060
  ${AndIf} $0 != 1072
    Abort "Не удалось удалить службу ControlTime."
  ${EndIf}
  DeleteRegValue HKLM "Software\Microsoft\Windows\CurrentVersion\Run" "ControlTime"
  RMDir /r /REBOOTOK "$INSTDIR\app"
  RMDir /r "$INSTDIR\private"
  Delete "$INSTDIR\Uninstall.exe"
  Delete "$INSTDIR\settings.json"
  Delete "$INSTDIR\usage.json"
  Delete "$SMPROGRAMS\ControlTime.lnk"
  RMDir /REBOOTOK "$INSTDIR"
  DeleteRegKey HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\ControlTime"
SectionEnd
