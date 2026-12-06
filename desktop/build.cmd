@echo off
setlocal
set "framework=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319"
"%framework%\csc.exe" /nologo /langversion:5 /codepage:65001 /target:winexe /optimize+ /platform:x64 ^
  /out:"%~dp0..\PersonalWorkbench.exe" ^
  /reference:"%framework%\System.Runtime.Serialization.dll" ^
  /reference:"%framework%\System.Net.Http.dll" ^
  /reference:"%framework%\System.IO.Compression.dll" ^
  /reference:"%framework%\System.Windows.Forms.dll" ^
  /reference:"%framework%\System.Drawing.dll" ^
  /lib:"%WINDIR%\Microsoft.NET\assembly\GAC_MSIL\System.Speech\v4.0_4.0.0.0__31bf3856ad364e35" ^
  /reference:"System.Speech.dll" ^
  /reference:"%framework%\System.Xaml.dll" ^
  /reference:"%framework%\WPF\PresentationFramework.dll" ^
  /reference:"%framework%\WPF\PresentationCore.dll" ^
  /reference:"%framework%\WPF\WindowsBase.dll" ^
  "%~dp0PersonalWorkbench.cs" "%~dp0SystemReminder.cs" "%~dp0ReminderMode.cs" "%~dp0WorkbenchProfile.cs" "%~dp0WorkbenchSettings.cs" "%~dp0SettingsDialog.cs" ^
  "%~dp0AssistantInstructions.cs" "%~dp0InstructionsDialog.cs" ^
  "%~dp0LocalLibrary.cs" "%~dp0StudyLibrary.cs" "%~dp0StudyPaths.cs" "%~dp0StudyPageCache.cs" "%~dp0StudyCacheRefresh.cs" ^
  "%~dp0VoiceInput.cs" "%~dp0StudyPlan.cs" "%~dp0StudyArchive.cs" "%~dp0StudyDialogs.cs" "%~dp0StudyHubDialog.cs" "%~dp0LocalAgent.cs" "%~dp0AgentMarkdown.cs" "%~dp0AgentTranscript.cs" "%~dp0AgentDialogs.cs" "%~dp0WindowChrome.cs" ^
  "%~dp0WorkbenchView.cs" "%~dp0ConversationWindow.cs" "%~dp0LocalToolsDialog.cs" "%~dp0ModelConnection.cs" "%~dp0ModelCredentialStore.cs" "%~dp0KnowledgeMap.cs"
exit /b %errorlevel%
