; One file that sets up NeuroGrid for the current user, without questions and without administrator rights. Built by tools/pack.ps1.
Unicode true
!include MUI2.nsh
!include LogicLib.nsh
!include WinVer.nsh
!include x64.nsh

!define KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\NeuroGrid"
!define HOME "$LOCALAPPDATA\Programs\NeuroGrid"

Name "NeuroGrid"
OutFile "${OUT}"
RequestExecutionLevel user
SetCompressor /SOLID lzma
BrandingText " "
ShowInstDetails nevershow
ShowUninstDetails nevershow
AutoCloseWindow true
VIProductVersion "${VERSION}.0"
VIAddVersionKey "ProductName" "NeuroGrid"
VIAddVersionKey "FileDescription" "NeuroGrid Setup"
VIAddVersionKey "FileVersion" "${VERSION}"
VIAddVersionKey "ProductVersion" "${VERSION}"
VIAddVersionKey "LegalCopyright" ""

!define MUI_ICON "NeuroGrid.ico"
!define MUI_UNICON "NeuroGrid.ico"
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "German"
!insertmacro MUI_LANGUAGE "English"

LangString StillOpen ${LANG_GERMAN} "NeuroGrid ist noch offen. Bitte beende es und klicke dann auf „Wiederholen“."
LangString StillOpen ${LANG_ENGLISH} "NeuroGrid is still open. Please close it and then click “Retry”."
LangString TooOld ${LANG_GERMAN} "NeuroGrid braucht Windows 10 oder 11 mit 64 Bit."
LangString TooOld ${LANG_ENGLISH} "NeuroGrid needs Windows 10 or 11, 64 bit."
LangString Failed ${LANG_GERMAN} "NeuroGrid konnte nicht vollständig eingerichtet werden. Ist auf dem Laufwerk noch genug Platz?"
LangString Failed ${LANG_ENGLISH} "NeuroGrid could not be set up completely. Is there enough space left on the drive?"

; NeuroGrid is never ended by force, as it may be in the middle of a copy. Windows keeps programs that run from being written to.
; After its window is gone it may still need some seconds.
; $2 counts the files in use. Asking for the error flag also clears it, so it is not kept there.
!macro CountIfInUse FILE
  ${If} ${FileExists} "$INSTDIR\${FILE}"
    ClearErrors
    FileOpen $1 "$INSTDIR\${FILE}" a
    ${If} ${Errors}
      IntOp $2 $2 + 1
    ${Else}
      FileClose $1
    ${EndIf}
  ${EndIf}
!macroend

!macro WaitUntilClosed
  ${Do}
    ${For} $0 1 16
      StrCpy $2 0
      !insertmacro CountIfInUse "NeuroGrid.exe"
      !insertmacro CountIfInUse "UnityPlayer.dll"
      !insertmacro CountIfInUse "UnityCrashHandler64.exe"
      ${If} $2 == 0
        ${ExitFor}
      ${EndIf}
      Sleep 500
    ${Next}
    ${If} $2 == 0
      ${ExitDo}
    ${EndIf}
    ${If} ${Cmd} `MessageBox MB_RETRYCANCEL|MB_ICONEXCLAMATION "$(StillOpen)" /SD IDCANCEL IDCANCEL`
      SetErrorLevel 2
      Quit
    ${EndIf}
  ${Loop}
!macroend

; Only what belongs to the program. Whatever else someone has put there stays.
!macro RemoveProgram
  RMDir /r "$INSTDIR\NeuroGrid_Data"
  RMDir /r "$INSTDIR\MonoBleedingEdge"
  RMDir /r "$INSTDIR\D3D12"
  !include "${FILES}"
!macroend

Function .onInit
  ; Always the same place, also if another one was given.
  StrCpy $INSTDIR "${HOME}"
  ${IfNot} ${RunningX64}
  ${OrIfNot} ${AtLeastWin10}
    MessageBox MB_OK|MB_ICONSTOP "$(TooOld)" /SD IDOK
    SetErrorLevel 3
    Quit
  ${EndIf}
FunctionEnd

Section
  !insertmacro WaitUntilClosed
  !insertmacro RemoveProgram
  SetOutPath "$INSTDIR"
  ClearErrors
  File /r "${SOURCE}\*"
  File "/oname=Lizenzen.txt" "${LICENSES}"
  WriteUninstaller "$INSTDIR\NeuroGrid entfernen.exe"
  ${If} ${Errors}
    MessageBox MB_OK|MB_ICONSTOP "$(Failed)" /SD IDOK
    SetErrorLevel 4
    Quit
  ${EndIf}
  CreateShortcut "$SMPROGRAMS\NeuroGrid.lnk" "$INSTDIR\NeuroGrid.exe"
  CreateShortcut "$DESKTOP\NeuroGrid.lnk" "$INSTDIR\NeuroGrid.exe"
  WriteRegStr HKCU "${KEY}" "DisplayName" "NeuroGrid"
  WriteRegStr HKCU "${KEY}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKCU "${KEY}" "DisplayIcon" "$INSTDIR\NeuroGrid.exe"
  WriteRegStr HKCU "${KEY}" "Publisher" "NeuroGrid"
  WriteRegStr HKCU "${KEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${KEY}" "UninstallString" '"$INSTDIR\NeuroGrid entfernen.exe"'
  WriteRegStr HKCU "${KEY}" "QuietUninstallString" '"$INSTDIR\NeuroGrid entfernen.exe" /S'
  WriteRegDWORD HKCU "${KEY}" "EstimatedSize" ${SIZE}
  WriteRegDWORD HKCU "${KEY}" "NoModify" 1
  WriteRegDWORD HKCU "${KEY}" "NoRepair" 1
SectionEnd

Function .onInstSuccess
  ${IfNot} ${Silent}
    Exec '"$INSTDIR\NeuroGrid.exe"'
  ${EndIf}
FunctionEnd

; Never the folder it happens to lie in, somebody may have moved it to another program.
Function un.onInit
  StrCpy $INSTDIR "${HOME}"
FunctionEnd

; Settings and the arrangement of the rooms stay in %APPDATA%\NeuroGrid.
Section Uninstall
  !insertmacro WaitUntilClosed
  !insertmacro RemoveProgram
  Delete "$INSTDIR\Lizenzen.txt"
  Delete "$INSTDIR\NeuroGrid entfernen.exe"
  SetOutPath "$TEMP"
  RMDir "$INSTDIR"
  Delete "$SMPROGRAMS\NeuroGrid.lnk"
  Delete "$DESKTOP\NeuroGrid.lnk"
  DeleteRegKey HKCU "${KEY}"
SectionEnd
