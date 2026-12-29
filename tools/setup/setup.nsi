; The Windows setup program. Built by tools\publish.ps1, which passes VERSION, SOURCE, FILES and OUTPUT.
Unicode true
ManifestDPIAware true
SetCompressor /SOLID lzma
SetCompressorDictSize 64
RequestExecutionLevel user

!include MUI2.nsh
!include LogicLib.nsh
!include FileFunc.nsh
!include x64.nsh
!include WinVer.nsh

!define UNINSTALL_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\Dropzone"
!define RUN_KEY "Software\Microsoft\Windows\CurrentVersion\Run"

Name "Dropzone"
OutFile "${OUTPUT}"
InstallDir "$LOCALAPPDATA\Programs\Dropzone"
InstallDirRegKey HKCU "${UNINSTALL_KEY}" "InstallLocation"
BrandingText "Dropzone ${VERSION}"
ShowInstDetails nevershow
ShowUninstDetails nevershow

VIProductVersion "${VERSION}.0"
VIAddVersionKey "ProductName" "Dropzone"
VIAddVersionKey "FileDescription" "Dropzone Setup"
VIAddVersionKey "FileVersion" "${VERSION}"
VIAddVersionKey "ProductVersion" "${VERSION}"
VIAddVersionKey "LegalCopyright" "MIT license"

!define MUI_ICON "..\..\src\Dropzone\Assets\Dropzone.ico"
!define MUI_UNICON "..\..\src\Dropzone\Assets\Dropzone.ico"
!define MUI_WELCOMEFINISHPAGE_BITMAP "side.bmp"
!define MUI_UNWELCOMEFINISHPAGE_BITMAP "side.bmp"
!define MUI_ABORTWARNING
!define MUI_BGCOLOR 070708
!define MUI_TEXTCOLOR F4F1EA

!define MUI_WELCOMEPAGE_TITLE "Install Dropzone"
!define MUI_WELCOMEPAGE_TEXT "A floating shelf for files, images, links and text.$\r$\n$\r$\nDropzone is installed for your account only, so Windows does not ask for administrator rights. If you already have it, your shelves and settings stay."
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_TITLE "Dropzone is ready"
!define MUI_FINISHPAGE_TEXT "Press Ctrl+Shift+Space to show or hide the shelf, or shake the mouse while dragging something."
!define MUI_FINISHPAGE_RUN "$INSTDIR\Dropzone.exe"
!define MUI_FINISHPAGE_RUN_TEXT "Start Dropzone"
!define MUI_FINISHPAGE_SHOWREADME ""
!define MUI_FINISHPAGE_SHOWREADME_TEXT "Add a desktop shortcut"
!define MUI_FINISHPAGE_SHOWREADME_NOTCHECKED
!define MUI_FINISHPAGE_SHOWREADME_FUNCTION DesktopShortcut
!define MUI_PAGE_CUSTOMFUNCTION_SHOW FinishShow
!insertmacro MUI_PAGE_FINISH

!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "English"

Function .onInit
  ${IfNot} ${RunningX64}
  ${OrIfNot} ${AtLeastWin10}
    MessageBox MB_ICONSTOP "Dropzone needs 64-bit Windows 10 or 11." /SD IDOK
    Abort
  ${EndIf}
  SetShellVarContext current
FunctionEnd

; Themed checkboxes ignore the text colour, which would leave black words on black.
Function FinishShow
  System::Call 'uxtheme::SetWindowTheme(p $mui.FinishPage.Run, w " ", w " ")'
  System::Call 'uxtheme::SetWindowTheme(p $mui.FinishPage.ShowReadme, w " ", w " ")'
FunctionEnd

Function DesktopShortcut
  CreateShortcut "$DESKTOP\Dropzone.lnk" "$INSTDIR\Dropzone.exe"
FunctionEnd

Section
  SetOutPath "$INSTDIR"
  ; Updating: the old version saves its shelves, closes, and removes only its own files.
  ${If} ${FileExists} "$INSTDIR\uninstall.exe"
    ExecWait '"$INSTDIR\uninstall.exe" /S /UPDATE _?=$INSTDIR'
  ${EndIf}
  File /r "${SOURCE}\*.*"
  ; Closes a copy that was started from somewhere else, so the new one takes over.
  ExecWait '"$INSTDIR\Dropzone.exe" --quit'
  WriteUninstaller "$INSTDIR\uninstall.exe"
  CreateShortcut "$SMPROGRAMS\Dropzone.lnk" "$INSTDIR\Dropzone.exe"

  WriteRegStr HKCU "${UNINSTALL_KEY}" "DisplayName" "Dropzone"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "DisplayIcon" "$INSTDIR\Dropzone.exe"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "Publisher" "samanjoy2"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "URLInfoAbout" "https://github.com/samanjoy2/dropzone"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "UninstallString" '"$INSTDIR\uninstall.exe"'
  WriteRegStr HKCU "${UNINSTALL_KEY}" "QuietUninstallString" '"$INSTDIR\uninstall.exe" /S'
  WriteRegDWORD HKCU "${UNINSTALL_KEY}" "NoModify" 1
  WriteRegDWORD HKCU "${UNINSTALL_KEY}" "NoRepair" 1
  ${GetSize} "$INSTDIR" "/S=0K" $0 $1 $2
  WriteRegDWORD HKCU "${UNINSTALL_KEY}" "EstimatedSize" $0
SectionEnd

Section "Uninstall"
  SetShellVarContext current
  ExecWait '"$INSTDIR\Dropzone.exe" --quit'
  ; Generated at build time: deletes exactly the files that were installed, never the whole folder.
  !include "${FILES}"
  Delete "$INSTDIR\uninstall.exe"

  ${GetParameters} $0
  ClearErrors
  ${GetOptions} $0 "/UPDATE" $1
  ${If} ${Errors}
    SetOutPath "$TEMP"
    RMDir "$INSTDIR"
    Delete "$SMPROGRAMS\Dropzone.lnk"
    Delete "$DESKTOP\Dropzone.lnk"
    ; "Start with Windows", but only if it starts this copy.
    ReadRegStr $2 HKCU "${RUN_KEY}" "Dropzone"
    ${If} $2 == '"$INSTDIR\Dropzone.exe" --background'
      DeleteRegValue HKCU "${RUN_KEY}" "Dropzone"
    ${EndIf}
    DeleteRegKey HKCU "${UNINSTALL_KEY}"
    ${If} ${FileExists} "$LOCALAPPDATA\Dropzone\state.json"
      MessageBox MB_YESNO|MB_ICONQUESTION|MB_DEFBUTTON2 "Also delete your shelves and settings?$\r$\n$\r$\nThis includes pasted images, ZIPs and browser files that exist only on the shelf. Files you dropped from your folders are not touched." /SD IDNO IDNO keep
      RMDir /r "$LOCALAPPDATA\Dropzone"
      keep:
    ${EndIf}
  ${EndIf}
SectionEnd
