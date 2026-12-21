Unicode true
RequestExecutionLevel user
!include "MUI2.nsh"
!include "x64.nsh"
Name "Quishot"
VIProductVersion "${APP_VERSION}.0"
VIAddVersionKey "FileVersion" "${APP_VERSION}"
VIAddVersionKey "ProductVersion" "${PRODUCT_VERSION}"
VIAddVersionKey "ProductName" "Quishot"
VIAddVersionKey "FileDescription" "Quishot Setup"
VIAddVersionKey "LegalCopyright" "Copyright (c) 2026 Quishot contributors"
OutFile "..\artifacts\QuishotSetup.exe"
InstallDir "$LOCALAPPDATA\Programs\Quishot"
Icon "..\Quishot\Quishot.ico"
UninstallIcon "..\Quishot\Quishot.ico"
SetCompress off
!define PRODUCTKEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\Quishot"
!define MUI_FINISHPAGE_RUN "$INSTDIR\Quishot.exe"
!define MUI_ABORTWARNING
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "English"

!macro RequireClosed
  System::Call 'kernel32::OpenEventW(i 0x100000, i 0, w "Local\Quishot.Show") p.r0'
  StrCmp $0 0 closed
  System::Call 'kernel32::CloseHandle(p r0)'
  MessageBox MB_OK|MB_ICONEXCLAMATION "Quit Quishot from the system tray first." /SD IDOK
  SetErrorLevel 2
  Abort
  closed:
!macroend

Function .onInit
  ${IfNot} ${RunningX64}
    MessageBox MB_OK|MB_ICONEXCLAMATION "Quishot requires 64-bit Windows." /SD IDOK
    Abort
  ${EndIf}
  !insertmacro RequireClosed
FunctionEnd

Function un.onInit
  !insertmacro RequireClosed
FunctionEnd

Section
  SetShellVarContext current
  SetOutPath "$INSTDIR"
  File "..\artifacts\Quishot\Quishot.exe"
  File /oname=LICENSE.txt "..\LICENSE"
  SetOutPath "$INSTDIR\Notices"
  File "..\artifacts\Quishot\Notices\*.txt"
  SetOutPath "$INSTDIR"
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  CreateShortcut "$SMPROGRAMS\Quishot.lnk" "$INSTDIR\Quishot.exe"
  CreateShortcut "$DESKTOP\Quishot.lnk" "$INSTDIR\Quishot.exe"
  WriteRegStr HKCU "${PRODUCTKEY}" "DisplayName" "Quishot"
  WriteRegStr HKCU "${PRODUCTKEY}" "DisplayVersion" "${APP_VERSION}"
  WriteRegStr HKCU "${PRODUCTKEY}" "DisplayIcon" "$INSTDIR\Quishot.exe"
  WriteRegStr HKCU "${PRODUCTKEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${PRODUCTKEY}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegStr HKCU "${PRODUCTKEY}" "QuietUninstallString" '"$INSTDIR\Uninstall.exe" /S'
  WriteRegDWORD HKCU "${PRODUCTKEY}" "NoModify" 1
  WriteRegDWORD HKCU "${PRODUCTKEY}" "NoRepair" 1
SectionEnd

Section "Uninstall"
  SetShellVarContext current
  ReadRegStr $0 HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "Quishot"
  StrCmp $0 '"$INSTDIR\Quishot.exe" --tray' 0 +2
    DeleteRegValue HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "Quishot"
  DeleteRegKey HKCU "${PRODUCTKEY}"
  Delete "$SMPROGRAMS\Quishot.lnk"
  Delete "$DESKTOP\Quishot.lnk"
  Delete "$INSTDIR\Quishot.exe"
  Delete "$INSTDIR\LICENSE.txt"
  Delete "$INSTDIR\Notices\Inter.txt"
  Delete "$INSTDIR\Notices\ScreenRecorderLib.txt"
  Delete "$INSTDIR\Notices\DotNet.txt"
  Delete "$INSTDIR\Notices\DotNet-Third-Party.txt"
  Delete "$INSTDIR\Notices\WindowsDesktop.txt"
  RMDir "$INSTDIR\Notices"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"
SectionEnd
