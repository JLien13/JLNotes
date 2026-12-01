; =============================================================================
; How Setup starts an app. The same file in every installer of ours that starts
; one. The master copy is installer\common\Launch.iss in the hq repo: change it
; there first, then copy it, unchanged, into the others. Each repo's tests pin
; its copy.
;
; Setup never starts the app as its own child. Setup runs under Windows'
; Redirection Guard, and a program started by a guarded program inherits the
; guard and Setup's environment, and hands both on to everything it starts.
; Under the guard Windows will not follow a folder link made without admin
; rights (error 448, "untrusted mount point"). On 2026-11-30 an app of ours that
; its installer had started could not open folders of its own that are such
; links, and it carried the environment of the program the installer ran from.
;
; So Setup hands Explorer a shortcut to the app, the way a person opens one from
; the Start menu. Windows starts the app from an Explorer of its own, not from
; Setup: as the signed-in user, with that user's own environment, in the app's
; own folder, not elevated and not guarded (measured 2026-12-01 with a throwaway
; installer that includes this file). A shortcut, not the program itself:
; handed the program, Explorer starts it in the Windows system folder.
; Setup keeps its own guard: it is not switched off here or anywhere.
;
; An app script #defines MyAppName and MyAppExeName, then #includes this file.
; Only where a product differs, it also #defines, before the #include:
;   MyLaunchExeName  the program to start when it is not MyAppExeName (a tray
;                    icon that sits beside a service)
;   MyLaunchLabel    the Launch box's words. Default: Launch <MyAppName>
;   MyLaunchCheck    a [Code] function the Launch box waits on, for an app that
;                    would refuse to start in some cases. Default: always shown
;   MySilentStart    "no" for a product with no update of its own: a silent run
;                    then starts nothing. Or a [Code] function a silent run
;                    waits on. Default: every silent run brings the app back
; Anything else Setup opens for the person (a second shortcut that carries an
; option, a guide) goes through ViaExplorer too, never straight from [Run]:
; #define a name for it, as StartApp is defined below, and start the line with it.
; =============================================================================

#define ViaExplorer(str Path) 'Filename: "{win}\explorer.exe"; Parameters: """' + Path + '"""'
#define StartApp ViaExplorer('{app}\' + MyAppName + '.lnk')
#ifndef MyLaunchExeName
  #define MyLaunchExeName MyAppExeName
#endif
#ifndef MyLaunchLabel
  #define MyLaunchLabel "Launch " + MyAppName
#endif
#ifndef MyLaunchCheck
  #define MyLaunchCheck ""
#endif
#ifndef MySilentStart
  #define MySilentStart ""
#endif

[Icons]
; The shortcut Setup hands to Explorer. It starts the app in its own folder.
Name: "{app}\{#MyAppName}"; Filename: "{app}\{#MyLaunchExeName}"

[Run]
; The wizard: the usual Launch box on the Finished page, ticked, on every install.
{#StartApp}; Description: "{#MyLaunchLabel}"; Flags: postinstall nowait skipifsilent runasoriginaluser{#MyLaunchCheck == "" ? "" : "; Check: " + MyLaunchCheck}
; A silent run (the app's own update) has no pages, so Setup brings the app back.
#if MySilentStart != "no"
{#StartApp}; Flags: nowait skipifnotsilent runasoriginaluser{#MySilentStart == "" ? "" : "; Check: " + MySilentStart}
#endif
