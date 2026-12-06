using System;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

[DataContract]
internal sealed class WorkbenchSettings
{
    [DataMember(Name = "startup")] public string Startup { get; set; }
    [DataMember(Name = "largerText")] public int LargerText { get; set; }
    [DataMember(Name = "autoCollapseTree")] public bool AutoCollapseTree { get; set; }
    [DataMember(Name = "knowledgeDirectory")] public string KnowledgeDirectory { get; set; }
    [DataMember(Name = "allowOpenOriginal")] public bool AllowOpenOriginal { get; set; }
    [DataMember(Name = "rememberLastNode")] public bool RememberLastNode { get; set; }
    [DataMember(Name = "enableModel")] public bool EnableModel { get; set; }
    [DataMember(Name = "apiBase")] public string ApiBase { get; set; }
    [DataMember(Name = "modelName")] public string ModelName { get; set; }
    [DataMember(Name = "deepSeekEffort")] public string DeepSeekEffort { get; set; }
    [DataMember(Name = "enableGuidanceShortcuts")] public bool EnableGuidanceShortcuts { get; set; }
    [DataMember(Name = "enableLocalTools")] public bool EnableLocalTools { get; set; }
    [DataMember(Name = "enableReviewReminder")] public bool EnableReviewReminder { get; set; }
    [DataMember(Name = "enableSystemReminder")] public bool EnableSystemReminder { get; set; }
    [DataMember(Name = "reminderTime")] public string ReminderTime { get; set; }

    public WorkbenchSettings() { ApplyDefaults(); }

    [OnDeserializing]
    private void OnLoad(StreamingContext context) { ApplyDefaults(); }

    private void ApplyDefaults()
    {
        Startup = "last";
        LargerText = 0;
        AutoCollapseTree = true;
        KnowledgeDirectory = "";
        AllowOpenOriginal = true;
        RememberLastNode = true;
        ApiBase = "https://api.deepseek.com";
        ModelName = "deepseek-flash";
        DeepSeekEffort = DeepSeekThinking.Default;
        EnableGuidanceShortcuts = true;
        EnableLocalTools = true;
        EnableReviewReminder = true;
        EnableSystemReminder = false;
        ReminderTime = "20:00";
    }

    public string ResolveKnowledgeDirectory(string defaultDirectory)
    {
        return String.IsNullOrWhiteSpace(KnowledgeDirectory) ? defaultDirectory : Path.GetFullPath(KnowledgeDirectory);
    }
}

internal sealed class SettingsStore
{
    public string FilePath { get; private set; }
    public ModelSession Model { get; private set; }
    public AssistantInstructions Instructions { get; private set; }

    public SettingsStore(string dataDirectory, string modelScopeDirectory)
    {
        FilePath = Path.Combine(dataDirectory, WorkbenchProfile.SettingsFileName);
        Model = new ModelSession(modelScopeDirectory);
        Instructions = new AssistantInstructions(dataDirectory);
    }

    public static WorkbenchSettings Load(string dataDirectory)
    {
        FileStream input;
        try { input = File.OpenRead(Path.Combine(dataDirectory, WorkbenchProfile.SettingsFileName)); }
        catch (FileNotFoundException) { return new WorkbenchSettings(); }
        catch (DirectoryNotFoundException) { return new WorkbenchSettings(); }
        using (input)
            return (WorkbenchSettings)new DataContractJsonSerializer(typeof(WorkbenchSettings)).ReadObject(input);
    }

    public void Save(WorkbenchSettings settings)
    {
        WriteLocalState(FilePath, stream => new DataContractJsonSerializer(typeof(WorkbenchSettings)).WriteObject(stream, settings));
    }

    public static void WriteLocalState(string file, Action<Stream> write)
    {
        string folder = Path.GetDirectoryName(file);
        Directory.CreateDirectory(folder);
        string draft = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = File.Open(draft, FileMode.CreateNew, FileAccess.Write)) write(stream);
            if (File.Exists(file)) File.Replace(draft, file, null);
            else File.Move(draft, file);
        }
        finally { if (File.Exists(draft)) File.Delete(draft); }
    }
}
