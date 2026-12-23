; Per-user NSIS installer for awaex (win-x64 NativeAOT build).
; Invoked by .github/workflows/release.yml with /DTAG /DVERSION /DOUTFILE.

!include "MUI2.nsh"
!ifndef AWAEX_ROOT
  !define AWAEX_ROOT "${__FILEDIR__}\..\.."
!endif

Name "awaex"
OutFile "${OUTFILE}"
InstallDir "$LOCALAPPDATA\Programs\awaex"
InstallDirRegKey HKCU "Software\awaex" "InstallDir"
RequestExecutionLevel user
Icon "${AWAEX_ROOT}\src\awaex.Desktop\app.ico"
UninstallIcon "${AWAEX_ROOT}\src\awaex.Desktop\app.ico"

VIProductVersion "${VERSION}"
VIAddVersionKey "ProductName" "awaex"
VIAddVersionKey "FileVersion" "${TAG}"
VIAddVersionKey "ProductVersion" "${TAG}"

!define MUI_ABORTWARNING
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "English"

Section "Install"
  SetOutPath "$INSTDIR"
  File /x *.pdb "${AWAEX_ROOT}\publish\win-x64\*"

  WriteRegStr HKCU "Software\awaex" "InstallDir" "$INSTDIR"
  CreateDirectory "$SMPROGRAMS\awaex"
  CreateShortcut "$SMPROGRAMS\awaex\awaex.lnk" "$INSTDIR\awaex.Desktop.exe" "" "$INSTDIR\awaex.Desktop.exe" 0
  CreateShortcut "$DESKTOP\awaex.lnk" "$INSTDIR\awaex.Desktop.exe" "" "$INSTDIR\awaex.Desktop.exe" 0
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\awaex" "DisplayName" "awaex"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\awaex" "UninstallString" "$INSTDIR\Uninstall.exe"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\awaex" "DisplayIcon" "$INSTDIR\awaex.Desktop.exe"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\awaex" "DisplayVersion" "${TAG}"
SectionEnd

Section "Uninstall"
  Delete "$SMPROGRAMS\awaex\awaex.lnk"
  RMDir "$SMPROGRAMS\awaex"
  Delete "$DESKTOP\awaex.lnk"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir /r "$INSTDIR"
  DeleteRegKey HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\awaex"
  DeleteRegKey HKCU "Software\awaex"
SectionEnd
