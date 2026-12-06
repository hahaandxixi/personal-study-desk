using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Markup;

internal static class WorkbenchView
{
	public static Window Load(string path)
	{
		ParserContext parserContext = new ParserContext();
		parserContext.BaseUri = new Uri(Path.GetFullPath(path));
		ParserContext parserContext2 = parserContext;
		using (FileStream stream = File.OpenRead(path))
		{
			return (Window)XamlReader.Load(stream, parserContext2);
		}
	}

	public static void OpenOriginal(string file)
	{
		if (!File.Exists(file))
		{
			throw new FileNotFoundException("本机找不到这份原文。");
		}
		bool flag = file.EndsWith(".pptx", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".docx", StringComparison.OrdinalIgnoreCase);
		string text = Path.Combine(Environment.SystemDirectory, "notepad.exe");
		ProcessStartInfo processStartInfo = new ProcessStartInfo(flag ? file : text, flag ? "" : ("\"" + file + "\""));
		processStartInfo.UseShellExecute = true;
		Process.Start(processStartInfo);
	}
}
