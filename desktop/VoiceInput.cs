using System;
using System.Linq;
using System.Speech.Recognition;

// One-shot Chinese dictation. Uses the built-in desktop recognizer; if no zh-CN
// recognizer or microphone is available it reports a readable error instead of
// blocking the composer.
internal sealed class VoiceInput : IDisposable
{
    private SpeechRecognitionEngine engine;
    private bool listening;

    public bool Listening { get { return listening; } }
    public event Action<string> Recognized;
    public event Action<string> Failed;
    public event Action StateChanged;

    public static bool IsAvailable()
    {
        try
        {
            return SpeechRecognitionEngine.InstalledRecognizers().Any(info => info.Culture.Name == "zh-CN");
        }
        catch (Exception)
        {
            return false;
        }
    }

    public void Start()
    {
        if (listening) return;
        RecognizerInfo info;
        try
        {
            info = SpeechRecognitionEngine.InstalledRecognizers().FirstOrDefault(item => item.Culture.Name == "zh-CN");
        }
        catch (Exception error)
        {
            Report("语音识别不可用：" + error.Message);
            return;
        }
        if (info == null)
        {
            Report("没有安装中文语音识别。");
            return;
        }
        try
        {
            engine = new SpeechRecognitionEngine(info);
            engine.LoadGrammar(new DictationGrammar());
            engine.SetInputToDefaultAudioDevice();
            engine.InitialSilenceTimeout = TimeSpan.FromSeconds(5);
            engine.BabbleTimeout = TimeSpan.FromSeconds(3);
            engine.EndSilenceTimeout = TimeSpan.FromSeconds(1.2);
            engine.SpeechRecognized += OnSpeechRecognized;
            engine.RecognizeCompleted += OnRecognizeCompleted;
            engine.RecognizeAsync(RecognizeMode.Single);
            listening = true;
            RaiseState();
        }
        catch (Exception error)
        {
            Cleanup();
            Report("无法启动语音输入：" + error.Message);
        }
    }

    public void Stop()
    {
        if (engine != null)
        {
            try { engine.RecognizeAsyncCancel(); }
            catch (InvalidOperationException) { }
        }
        Cleanup();
        RaiseState();
    }

    public void Dispose() { Stop(); }

    private void OnSpeechRecognized(object sender, SpeechRecognizedEventArgs e)
    {
        if (e.Result == null || String.IsNullOrWhiteSpace(e.Result.Text)) return;
        if (Recognized != null) Recognized(e.Result.Text.Trim());
    }

    private void OnRecognizeCompleted(object sender, RecognizeCompletedEventArgs e)
    {
        Cleanup();
        RaiseState();
        if (e.Error != null)
        {
            Report("语音识别失败：" + e.Error.Message);
            return;
        }
        if (e.Cancelled || e.Result == null) Report("没有听清，再试一次。");
    }

    private void Cleanup()
    {
        listening = false;
        if (engine == null) return;
        try
        {
            engine.SpeechRecognized -= OnSpeechRecognized;
            engine.RecognizeCompleted -= OnRecognizeCompleted;
            engine.Dispose();
        }
        catch (Exception) { }
        engine = null;
    }

    private void Report(string message)
    {
        if (Failed != null) Failed(message);
    }

    private void RaiseState()
    {
        if (StateChanged != null) StateChanged();
    }
}
