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
  DetailPrint "Проверка запущенного окна ControlTime…"

  ; NSIS runs as x86 even on x64. PROCESSENTRY32W is 36 bytes + WCHAR[260].
  ; Only inspect the interactive copy at our exact path, never the service.
  System::Call 'kernel32::CreateToolhelp32Snapshot(i 2, i 0) p.r0'
  StrCmp $0 -1 failed
  System::Alloc 556
  Pop $1
  StrCmp $1 0 snapshotError
  System::Call '*$1(i 556)'
  System::Call 'kernel32::Process32FirstW(p r0, p r1) i.r7'
  StrCmp $7 0 enumerationError

  inspect:
    System::Call '*$1(i,i,i.r2,p,i,i,i,i,i,&w260.r3)'
    StrCmp $3 "ControlTime.exe" 0 next
    System::Call 'kernel32::ProcessIdToSessionId(i r2, *i .r4) i.r7'
    StrCmp $7 0 next
    StrCmp $4 0 next

    ; Query, terminate and wait on the same handle so a recycled PID is harmless.
    System::Call 'kernel32::OpenProcess(i 0x101001, i 0, i r2) p.r5 ?e'
    Pop $8
    ${If} $5 == 0
      ; ERROR_INVALID_PARAMETER means the process is already gone.
      StrCmp $8 87 next enumerationError
    ${EndIf}
    System::Call 'kernel32::QueryFullProcessImageNameW(p r5, i 0, w .r6, *i ${NSIS_MAX_STRLEN}) i.r7'
    ${If} $7 == 0
      System::Call 'kernel32::WaitForSingleObject(p r5, i 0) i.r7'
      StrCmp $7 0 release processError
    ${EndIf}
    StrCmp $6 "$INSTDIR\app\ControlTime.exe" 0 release
    DetailPrint "Закрытие окна ControlTime…"
    System::Call 'kernel32::TerminateProcess(p r5, i 0) i.r7'
    ; The window may have closed on its own after the path check.
    System::Call 'kernel32::WaitForSingleObject(p r5, i 10000) i.r7'
    StrCmp $7 0 release processError
  release:
    System::Call 'kernel32::CloseHandle(p r5)'
  next:
    System::Call 'kernel32::Process32NextW(p r0, p r1) i.r7 ?e'
    Pop $8
    StrCmp $7 0 0 inspect
    ; ERROR_NO_MORE_FILES is the normal end of enumeration.
    StrCmp $8 18 0 enumerationError
    System::Free $1
    System::Call 'kernel32::CloseHandle(p r0)'
    Goto done

  processError:
    System::Call 'kernel32::CloseHandle(p r5)'
  enumerationError:
    System::Free $1
  snapshotError:
    System::Call 'kernel32::CloseHandle(p r0)'
  failed:
    SetErrorLevel 23
    Abort "Не удалось проверить или закрыть окно ControlTime. Перезагрузите компьютер и повторите установку от имени администратора."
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
