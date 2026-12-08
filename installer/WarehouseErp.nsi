; Инсталатор на „Складова информационна система“ (NSIS 3, лиценз zlib/libpng).
; Компилира се от build/publish.ps1 след dotnet publish. Ръчно:
;   makensis /INPUTCHARSET UTF8 /DVERSION=1.0.0 /DPUBLISH_DIR=..\artifacts\publish\win-x64 installer\WarehouseErp.nsi
; Тиха инсталация: WarehouseErp-Setup-1.0.0-win-x64.exe /S [/D=C:\Път\До\Папка]  (/D трябва да е последен)
; Тиха деинсталация: "%ProgramFiles%\WarehouseErp\uninstall.exe" /S

Unicode true
ManifestDPIAware true
SetCompressor /SOLID lzma

!ifndef VERSION
  !error "Задайте версията с /DVERSION=X.Y.Z"
!endif
!ifndef PUBLISH_DIR
  !define PUBLISH_DIR "..\artifacts\publish\win-x64"
!endif
!ifndef OUTPUT_DIR
  !define OUTPUT_DIR "..\artifacts\installer"
!endif

!define APP_NAME "Складова информационна система"
!define APP_ID "WarehouseErp"
!define APP_EXE "WarehouseErp.exe"
!define APP_PUBLISHER "WarehouseErp"
!define UNINSTALL_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\${APP_ID}"
; Папка на данните под %ProgramData% (при SetShellVarContext all $APPDATA сочи към %ProgramData%).
!define DATA_SUBDIR "WarehouseErp"
; Добре известният SID на групата „Потребители“ (BUILTIN\Users); не зависи от езика на Windows.
!define USERS_SID "*S-1-5-32-545"

!include "MUI2.nsh"
!include "LogicLib.nsh"
!include "x64.nsh"
!include "WinVer.nsh"
!include "FileFunc.nsh"

Name "${APP_NAME}"
OutFile "${OUTPUT_DIR}\WarehouseErp-Setup-${VERSION}-win-x64.exe"
InstallDir "$PROGRAMFILES64\${APP_ID}"
InstallDirRegKey HKLM "${UNINSTALL_KEY}" "InstallLocation"
RequestExecutionLevel admin
BrandingText "${APP_NAME} ${VERSION}"
ShowInstDetails show
ShowUninstDetails show

; ---------- Страници ----------
!define MUI_ABORTWARNING
!define MUI_COMPONENTSPAGE_SMALLDESC

!insertmacro MUI_PAGE_WELCOME
!define MUI_PAGE_CUSTOMFUNCTION_LEAVE OnDirectoryLeave
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_COMPONENTS
!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_RUN
!define MUI_FINISHPAGE_RUN_TEXT "Стартирай програмата"
!define MUI_FINISHPAGE_RUN_FUNCTION LaunchAsCurrentUser
!insertmacro MUI_PAGE_FINISH

!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES

!insertmacro MUI_LANGUAGE "Bulgarian"

VIProductVersion "${VERSION}.0"
VIFileVersion "${VERSION}.0"
VIAddVersionKey /LANG=${LANG_BULGARIAN} "ProductName" "${APP_NAME}"
VIAddVersionKey /LANG=${LANG_BULGARIAN} "CompanyName" "${APP_PUBLISHER}"
VIAddVersionKey /LANG=${LANG_BULGARIAN} "FileDescription" "Инсталатор на ${APP_NAME}"
VIAddVersionKey /LANG=${LANG_BULGARIAN} "FileVersion" "${VERSION}"
VIAddVersionKey /LANG=${LANG_BULGARIAN} "ProductVersion" "${VERSION}"
VIAddVersionKey /LANG=${LANG_BULGARIAN} "LegalCopyright" "${APP_PUBLISHER}"

; ---------- Общи функции за инсталатора и деинсталатора ----------

; Спира, докато програмата е отворена при някой потребител (файловете ѝ са заключени).
!macro DEFINE_ENSURE_APP_CLOSED PREFIX
Function ${PREFIX}EnsureAppClosed
  check:
    nsExec::ExecToStack '"$SYSDIR\cmd.exe" /c ""$SYSDIR\tasklist.exe" /NH /FI "IMAGENAME eq ${APP_EXE}" | "$SYSDIR\find.exe" /I "${APP_EXE}""'
    Pop $0
    Pop $1
    ${If} $0 == 0
      MessageBox MB_RETRYCANCEL|MB_ICONEXCLAMATION "Програмата е отворена. Затворете я (при всички потребители) и натиснете „Повторен опит“." /SD IDCANCEL IDRETRY check
      SetErrorLevel 3
      Quit
    ${EndIf}
FunctionEnd
!macroend
!insertmacro DEFINE_ENSURE_APP_CLOSED ""
!insertmacro DEFINE_ENSURE_APP_CLOSED "un."

; Папката трябва да е празна, несъществуваща или с предишна инсталация. Така премахването на
; старата версия и деинсталирането никога не изтриват чужди файлове. Резултат в $0: 1 = позволена.
Function IsInstallDirAllowed
  ${DirState} "$INSTDIR" $0
  ${If} $0 == 1
  ${AndIfNot} ${FileExists} "$INSTDIR\${APP_EXE}"
    StrCpy $0 0
  ${Else}
    StrCpy $0 1
  ${EndIf}
FunctionEnd

Function OnDirectoryLeave
  Call IsInstallDirAllowed
  ${If} $0 == 0
    MessageBox MB_ICONEXCLAMATION "Папката „$INSTDIR“ не е празна. Изберете празна папка или папката на предишна инсталация на програмата."
    Abort
  ${EndIf}
FunctionEnd

; Стартира програмата с правата на текущия потребител, а не с администраторските права на инсталатора.
Function LaunchAsCurrentUser
  Exec '"$WINDIR\explorer.exe" "$INSTDIR\${APP_EXE}"'
FunctionEnd

Function .onInit
  ${IfNot} ${RunningX64}
  ${OrIfNot} ${AtLeastWin10}
    MessageBox MB_ICONSTOP "Програмата изисква 64-битов Windows 10 или Windows 11." /SD IDOK
    SetErrorLevel 4
    Quit
  ${EndIf}
  SetRegView 64
  SetShellVarContext all
  Call EnsureAppClosed
FunctionEnd

; ---------- Секции ----------

Section "Програма (задължително)" SecApp
  SectionIn RO

  Call IsInstallDirAllowed
  ${If} $0 == 0
    MessageBox MB_ICONSTOP "Папката „$INSTDIR“ не е празна. Изберете празна папка или папката на предишна инсталация на програмата." /SD IDOK
    SetErrorLevel 5
    Quit
  ${EndIf}

  ; Обновяване: старите файлове се премахват, за да не остават библиотеки от предишната версия.
  ; Данните са в %ProgramData% и не се засягат.
  ${If} ${FileExists} "$INSTDIR\${APP_EXE}"
    DetailPrint "Премахване на предишната версия от $INSTDIR"
    RMDir /r "$INSTDIR"
  ${EndIf}

  SetOutPath "$INSTDIR"
  File /r "${PUBLISH_DIR}\*.*"
  WriteUninstaller "$INSTDIR\uninstall.exe"

  ; Папки на данните с право за промяна за всички потребители на компютъра.
  ; Без това базата, създадена от един потребител, е само за четене за останалите.
  CreateDirectory "$APPDATA\${DATA_SUBDIR}\Data"
  CreateDirectory "$APPDATA\${DATA_SUBDIR}\Backups"
  CreateDirectory "$APPDATA\${DATA_SUBDIR}\Images"
  nsExec::ExecToLog '"$SYSDIR\icacls.exe" "$APPDATA\${DATA_SUBDIR}" /grant ${USERS_SID}:(OI)(CI)M /T /C /Q'
  Pop $0
  ${If} $0 != 0
    DetailPrint "Внимание: правата на $APPDATA\${DATA_SUBDIR} не бяха зададени (код $0)."
  ${EndIf}

  CreateShortcut "$SMPROGRAMS\${APP_NAME}.lnk" "$INSTDIR\${APP_EXE}" "" "$INSTDIR\${APP_EXE}" 0

  ; Запис в „Инсталирани приложения“.
  WriteRegStr HKLM "${UNINSTALL_KEY}" "DisplayName" "${APP_NAME}"
  WriteRegStr HKLM "${UNINSTALL_KEY}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKLM "${UNINSTALL_KEY}" "Publisher" "${APP_PUBLISHER}"
  WriteRegStr HKLM "${UNINSTALL_KEY}" "DisplayIcon" "$INSTDIR\${APP_EXE}"
  WriteRegStr HKLM "${UNINSTALL_KEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKLM "${UNINSTALL_KEY}" "UninstallString" '"$INSTDIR\uninstall.exe"'
  WriteRegStr HKLM "${UNINSTALL_KEY}" "QuietUninstallString" '"$INSTDIR\uninstall.exe" /S'
  WriteRegDWORD HKLM "${UNINSTALL_KEY}" "NoModify" 1
  WriteRegDWORD HKLM "${UNINSTALL_KEY}" "NoRepair" 1
  ${GetSize} "$INSTDIR" "/S=0K" $0 $1 $2
  IntFmt $0 "0x%08X" $0
  WriteRegDWORD HKLM "${UNINSTALL_KEY}" "EstimatedSize" "$0"
SectionEnd

Section "Пряк път на работния плот" SecDesktop
  CreateShortcut "$DESKTOP\${APP_NAME}.lnk" "$INSTDIR\${APP_EXE}" "" "$INSTDIR\${APP_EXE}" 0
SectionEnd

!insertmacro MUI_FUNCTION_DESCRIPTION_BEGIN
  !insertmacro MUI_DESCRIPTION_TEXT ${SecApp} "Програмата и .NET 10 (не е нужно нищо друго). Данните се пазят в %ProgramData%\${DATA_SUBDIR}."
  !insertmacro MUI_DESCRIPTION_TEXT ${SecDesktop} "Икона за стартиране на работния плот на всички потребители."
!insertmacro MUI_FUNCTION_DESCRIPTION_END

; ---------- Деинсталиране ----------

Function un.onInit
  SetRegView 64
  SetShellVarContext all
  Call un.EnsureAppClosed
FunctionEnd

Section "Uninstall"
  Delete "$SMPROGRAMS\${APP_NAME}.lnk"
  Delete "$DESKTOP\${APP_NAME}.lnk"

  ${If} ${FileExists} "$INSTDIR\${APP_EXE}"
    RMDir /r "$INSTDIR"
  ${Else}
    Delete "$INSTDIR\uninstall.exe"
    RMDir "$INSTDIR"
  ${EndIf}

  DeleteRegKey HKLM "${UNINSTALL_KEY}"

  ; Базата, архивите и снимките не се изтриват: те са история на складовите движения.
  DetailPrint "Данните в $APPDATA\${DATA_SUBDIR} са запазени."
  MessageBox MB_ICONINFORMATION "Програмата е премахната.$\r$\n$\r$\nБазата данни, архивите и снимките в „$APPDATA\${DATA_SUBDIR}“ са запазени. Изтрийте тази папка ръчно, ако вече не са ви нужни." /SD IDOK
SectionEnd
