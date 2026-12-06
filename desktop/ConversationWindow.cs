using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Forms;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

internal sealed class ConversationWindow
{
	private sealed class ChatRow
	{
		public string Id { get; set; }

		public string Title { get; set; }

		public string Meta { get; set; }

		public string Group { get; set; }
	}

	private const int TurnPageSize = 40;

	private readonly string desktop;

	private readonly string bookmark;

	private readonly string indexDirectory;

	private readonly KnowledgeCatalog catalog;

	private readonly SettingsStore settingsStore;

	private readonly LocalAgent agent;

	private readonly System.Windows.Controls.TextBox input;

	private readonly System.Windows.Controls.TextBox chatSearch;

	private readonly TextBlock chatSearchHint;

	private readonly System.Windows.Controls.ListBox chats;

	private readonly StackPanel messages;

	private readonly System.Windows.Controls.MenuItem sendLocalSources;

	private readonly ToggleButton guidanceToggle;

	private readonly ToggleButton attachToggle;

	private readonly Grid consentRow;

	private readonly TextBlock guidanceConsent;

	private readonly System.Windows.Controls.Button cancelGuidance;

	private readonly TextBlock guidanceEmptyHint;

	private readonly System.Windows.Controls.Button sendButton;

	private readonly System.Windows.Controls.Button thinkingButton;

	private readonly System.Windows.Controls.Button studyModeButton;

	private readonly System.Windows.Controls.Button voiceButton;

	private readonly System.Windows.Controls.Button failureDetails;

	private readonly TextBlock chatTitle;

	private readonly TextBlock chatMeta;

	private readonly TextBlock chatListEmpty;

	private readonly TextBlock inputHint;

	private readonly TextBlock charCount;

	private readonly TextBlock composerNotice;

	private readonly TextBlock sendingStatus;

	private readonly ColumnDefinition sidebarColumn;

	private readonly Border sidebar;

	private readonly System.Windows.Controls.Button sidebarToggle;

	private readonly Border reviewReminder;

	private readonly TextBlock reviewReminderText;

	private readonly AgentTranscript renderer;

	private readonly Dictionary<string, string> inactiveDrafts = new Dictionary<string, string>();

	private readonly List<UIElement> pendingUi = new List<UIElement>();

	private WorkbenchSettings settings;

	private AgentData data;

	private string chatId;

	private string nextEffort;

	private string studyMode;

	private VoiceInput voiceInput;

	private string failureMessage;

	private bool missingModelKey;

	private bool refreshing;

	private bool busy;

	private bool compact;

	private bool sidebarVisible = true;

	private int visibleTurns = 40;

	private CancellationTokenSource runCancellation;

	private DispatcherTimer noticeTimer;

	private DispatcherTimer reviewTimer;

	private NotifyIcon reviewNotify;

	private int dismissedDue;

	private int notifiedDue;

	private Grid emptyHost;

	public Window Window { get; private set; }

	public ConversationWindow(string desktop, string bookmark, string indexDirectory, KnowledgeCatalog catalog, SettingsStore settingsStore, WorkbenchSettings settings, LocalAgent agent)
	{
		this.desktop = desktop;
		this.bookmark = bookmark;
		this.indexDirectory = indexDirectory;
		this.catalog = catalog;
		this.settingsStore = settingsStore;
		this.settings = settings;
		this.agent = agent;
		data = agent.Load();
		chatId = data.LastChat;
		studyMode = StudyPlan.ProfileOf(agent.Learning(data)).DefaultMode;
		if (settings.EnableSystemReminder)
		{
			bool flag = SystemReminder.Exists();
			string message = "";
			bool flag2 = flag || SystemReminder.Apply(true, settings.ReminderTime, out message);
			LogReminder("startup exists=" + flag + " applied=" + flag2 + " err=" + message);
		}
		Window = WorkbenchView.Load(Path.Combine(desktop, "Conversation.xaml"));
		input = Get<System.Windows.Controls.TextBox>("MessageInput");
		chatSearch = Get<System.Windows.Controls.TextBox>("ChatSearch");
		chatSearchHint = Get<TextBlock>("ChatSearchHint");
		chats = Get<System.Windows.Controls.ListBox>("ChatList");
		messages = Get<StackPanel>("Messages");
		sendLocalSources = Get<System.Windows.Controls.MenuItem>("SendLocalSources");
		guidanceToggle = Get<ToggleButton>("GuidanceToggle");
		attachToggle = Get<ToggleButton>("AttachToggle");
		consentRow = Get<Grid>("ConsentRow");
		guidanceConsent = Get<TextBlock>("GuidanceConsent");
		guidanceEmptyHint = Get<TextBlock>("GuidanceEmptyHint");
		cancelGuidance = Get<System.Windows.Controls.Button>("CancelGuidance");
		sendButton = Get<System.Windows.Controls.Button>("SendButton");
		thinkingButton = Get<System.Windows.Controls.Button>("ThinkingButton");
		studyModeButton = Get<System.Windows.Controls.Button>("StudyModeButton");
		voiceButton = Get<System.Windows.Controls.Button>("VoiceButton");
		thinkingButton.Click += delegate
		{
			ChooseThinking();
		};
		studyModeButton.Click += delegate
		{
			ChooseStudyMode();
		};
		if (VoiceInput.IsAvailable())
		{
			voiceButton.Click += delegate
			{
				ToggleVoice();
			};
		}
		else
		{
			voiceButton.Visibility = Visibility.Collapsed;
		}
		failureDetails = Get<System.Windows.Controls.Button>("FailureDetails");
		chatTitle = Get<TextBlock>("ChatTitle");
		chatMeta = Get<TextBlock>("ChatMeta");
		chatListEmpty = Get<TextBlock>("ChatListEmpty");
		inputHint = Get<TextBlock>("InputHint");
		charCount = Get<TextBlock>("CharCount");
		composerNotice = Get<TextBlock>("ComposerNotice");
		sendingStatus = Get<TextBlock>("SendingStatus");
		sidebarColumn = Get<ColumnDefinition>("SidebarColumn");
		sidebar = Get<Border>("Sidebar");
		sidebarToggle = Get<System.Windows.Controls.Button>("SidebarToggle");
		reviewReminder = Get<Border>("ReviewReminder");
		reviewReminderText = Get<TextBlock>("ReviewReminderText");
		renderer = new AgentTranscript(Window, settings, catalog, OpenKnowledgeNode, SetComposerNotice, RetryLatest, RecordPractice);
		WindowChrome.UseDarkTitleBar(Window);
		foreach (System.Windows.Controls.MenuItem item in input.ContextMenu.Items.OfType<System.Windows.Controls.MenuItem>())
		{
			if (item.Command != null)
			{
				item.CommandTarget = input;
			}
		}
		guidanceToggle.Checked += delegate
		{
			attachToggle.IsChecked = false;
			sendLocalSources.IsChecked = false;
			UpdateInput();
		};
		guidanceToggle.Unchecked += delegate
		{
			UpdateInput();
		};
		attachToggle.Checked += delegate
		{
			guidanceToggle.IsChecked = false;
			sendLocalSources.IsChecked = true;
			UpdateInput();
		};
		attachToggle.Unchecked += delegate
		{
			sendLocalSources.IsChecked = false;
			UpdateInput();
		};
		sendLocalSources.Checked += delegate
		{
			attachToggle.IsChecked = true;
		};
		sendLocalSources.Unchecked += delegate
		{
			if (attachToggle.IsChecked == true)
			{
				attachToggle.IsChecked = false;
			}
		};
		cancelGuidance.Click += delegate
		{
			guidanceToggle.IsChecked = false;
			SetComposerNotice(null);
			guidanceToggle.Focus();
		};
		failureDetails.Click += delegate
		{
			if (missingModelKey)
			{
				OpenSettings(true);
				input.Focus();
			}
			else
			{
				System.Windows.MessageBox.Show(Window, failureMessage, (string)failureDetails.Content, MessageBoxButton.OK, MessageBoxImage.Exclamation);
			}
		};
		input.TextChanged += delegate
		{
			if (composerNotice.Visibility == Visibility.Visible)
			{
				SetComposerNotice(null);
			}
			UpdateInput();
		};
		chatSearch.TextChanged += delegate
		{
			chatSearchHint.Visibility = ((chatSearch.Text.Length != 0) ? Visibility.Collapsed : Visibility.Visible);
			RefreshChats();
		};
		chats.SelectionChanged += delegate
		{
			ChatRow chatRow = chats.SelectedItem as ChatRow;
			if (!refreshing && chatRow != null && chatRow.Id != chatId)
			{
				SwitchChat(chatRow.Id);
				RenderTranscript(true);
			}
		};
		chats.PreviewMouseRightButtonDown += delegate(object sender, MouseButtonEventArgs e)
		{
			SelectChatAt(e.GetPosition(chats));
		};
		AttachChatMenu();
		Get<System.Windows.Controls.Button>("NewChat").Click += delegate
		{
			NewChat();
		};
		sendButton.Click += async delegate
		{
			await Send();
		};
		Get<System.Windows.Controls.Button>("LocalToolsButton").Click += delegate
		{
			OpenLocalTools();
		};
		Get<System.Windows.Controls.Button>("StudyButton").Click += delegate
		{
			OpenStudyHub();
		};
		System.Windows.Controls.Button button = Get<System.Windows.Controls.Button>("MoreButton");
		System.Windows.Controls.ContextMenu moreMenu = new System.Windows.Controls.ContextMenu
		{
			PlacementTarget = button,
			Placement = PlacementMode.Bottom
		};
		AddMenuAction(moreMenu, "本机工具", OpenLocalTools);
		AddMenuAction(moreMenu, "助手指令", OpenMemory);
		button.ContextMenu = moreMenu;
		button.Click += delegate
		{
			moreMenu.IsOpen = true;
		};
		Get<System.Windows.Controls.Button>("KnowledgeButton").Click += delegate
		{
			OpenKnowledge(null);
		};
		Get<System.Windows.Controls.Button>("MemoryButton").Click += delegate
		{
			OpenMemory();
		};
		Get<System.Windows.Controls.Button>("SettingsButton").Click += delegate
		{
			OpenSettings();
		};
		sidebarToggle.Click += delegate
		{
			sidebarVisible = !sidebarVisible;
			ApplySidebar();
		};
		Get<System.Windows.Controls.Button>("ReviewNowButton").Click += delegate
		{
			dismissedDue = CurrentDue();
			OpenStudyHub(1);
		};
		Get<System.Windows.Controls.Button>("DismissReminderButton").Click += delegate
		{
			dismissedDue = CurrentDue();
			reviewReminder.Visibility = Visibility.Collapsed;
		};
		Window.PreviewKeyDown += async delegate(object sender, System.Windows.Input.KeyEventArgs e)
		{
			if (e.Key == Key.Escape && busy)
			{
				e.Handled = true;
				StopRun();
			}
			else if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
			{
				if (e.Key == Key.F)
				{
					e.Handled = true;
					chatSearch.Focus();
					chatSearch.SelectAll();
				}
				else if (!busy)
				{
					if (e.Key == Key.N)
					{
						e.Handled = true;
						NewChat();
					}
					else if (e.Key == Key.K)
					{
						e.Handled = true;
						OpenKnowledge(null);
					}
					else if (e.Key == Key.OemComma)
					{
						e.Handled = true;
						OpenSettings();
					}
					else if (e.Key == Key.End && !input.IsKeyboardFocusWithin)
					{
						e.Handled = true;
						Get<ScrollViewer>("Transcript").ScrollToEnd();
					}
					else if (e.Key == Key.Return && (input.IsKeyboardFocusWithin || guidanceToggle.IsKeyboardFocusWithin || cancelGuidance.IsKeyboardFocusWithin || sendButton.IsKeyboardFocusWithin))
					{
						e.Handled = true;
						if (!e.IsRepeat)
						{
							await Send();
						}
					}
				}
			}
		};
		Window.SizeChanged += delegate
		{
			ApplyLayout();
		};
		Window.Closed += delegate
		{
			if (runCancellation != null)
			{
				try
				{
					runCancellation.Cancel();
				}
				catch (ObjectDisposedException)
				{
				}
			}
			if (noticeTimer != null)
			{
				noticeTimer.Stop();
			}
			if (reviewTimer != null)
			{
				reviewTimer.Stop();
			}
			if (reviewNotify != null)
			{
				reviewNotify.Visible = false;
				reviewNotify.Dispose();
				reviewNotify = null;
			}
			if (voiceInput != null)
			{
				voiceInput.Dispose();
			}
		};
		RefreshChats();
		RenderTranscript(true);
		UpdateInput();
		ApplyLayout();
		reviewTimer = new DispatcherTimer
		{
			Interval = TimeSpan.FromMinutes(10.0)
		};
		reviewTimer.Tick += delegate
		{
			RefreshReviewReminder();
		};
		reviewTimer.Start();
		RefreshReviewReminder();
		ScrollViewer transcript = Get<ScrollViewer>("Transcript");
		System.Windows.Controls.Button scrollButton = Get<System.Windows.Controls.Button>("ScrollToBottom");
		transcript.SizeChanged += delegate
		{
			UpdateEmptyHost();
		};
		transcript.ScrollChanged += delegate
		{
			bool flag3 = transcript.VerticalOffset < transcript.ExtentHeight - transcript.ViewportHeight - 48.0;
			scrollButton.Visibility = ((!flag3 || !(transcript.ExtentHeight > transcript.ViewportHeight + 8.0)) ? Visibility.Collapsed : Visibility.Visible);
		};
		scrollButton.Click += delegate
		{
			transcript.ScrollToEnd();
		};
	}

	private T Get<T>(string name) where T : class
	{
		return (T)Window.FindName(name);
	}

	private static System.Windows.Controls.MenuItem AddMenuAction(System.Windows.Controls.ContextMenu menu, string title, Action action)
	{
		System.Windows.Controls.MenuItem menuItem = new System.Windows.Controls.MenuItem();
		menuItem.Header = title;
		System.Windows.Controls.MenuItem menuItem2 = menuItem;
		menuItem2.Click += delegate
		{
			action();
		};
		menu.Items.Add(menuItem2);
		return menuItem2;
	}

	private static TextBlock Text(string value, double size, string brushKey, FrameworkElement scope)
	{
		TextBlock textBlock = new TextBlock();
		textBlock.Text = value;
		textBlock.FontSize = size;
		textBlock.Foreground = (System.Windows.Media.Brush)scope.FindResource(brushKey);
		textBlock.TextWrapping = TextWrapping.Wrap;
		return textBlock;
	}

	private AgentChat CurrentChat()
	{
		return data.Chats.FirstOrDefault((AgentChat chat) => chat.Id == chatId);
	}

	private void AttachChatMenu()
	{
		System.Windows.Controls.ContextMenu contextMenu = new System.Windows.Controls.ContextMenu();
		System.Windows.Controls.MenuItem menuItem = AddMenuAction(contextMenu, "重命名…", RenameChat);
		System.Windows.Controls.MenuItem menuItem2 = AddMenuAction(contextMenu, "删除对话", DeleteChat);
		menuItem.InputGestureText = "";
		menuItem2.InputGestureText = "";
		chats.ContextMenu = contextMenu;
	}

	private void SelectChatAt(System.Windows.Point point)
	{
		DependencyObject dependencyObject = chats.InputHitTest(point) as DependencyObject;
		while (dependencyObject != null && !(dependencyObject is ListBoxItem))
		{
			dependencyObject = VisualTreeHelper.GetParent(dependencyObject);
		}
		ListBoxItem listBoxItem = dependencyObject as ListBoxItem;
		if (listBoxItem != null)
		{
			listBoxItem.IsSelected = true;
		}
	}

	private void RenameChat()
	{
		ChatRow chatRow = chats.SelectedItem as ChatRow;
		if (chatRow == null)
		{
			return;
		}
		string text = PromptDialog.Show(Window, "重命名对话", "对话标题", chatRow.Title);
		if (text == null)
		{
			return;
		}
		try
		{
			data = agent.RenameChat(chatRow.Id, text);
			RefreshChats();
			UpdateChatHeader();
		}
		catch (Exception ex)
		{
			System.Windows.MessageBox.Show(Window, ex.Message, "无法重命名", MessageBoxButton.OK, MessageBoxImage.Exclamation);
		}
	}

	private void DeleteChat()
	{
		ChatRow chatRow = chats.SelectedItem as ChatRow;
		if (chatRow == null || System.Windows.MessageBox.Show(Window, "删除「" + chatRow.Title + "」？这条对话的记录会被移除。", "删除对话", MessageBoxButton.YesNo, MessageBoxImage.Exclamation, MessageBoxResult.No) != MessageBoxResult.Yes)
		{
			return;
		}
		try
		{
			data = agent.DeleteChat(chatRow.Id);
			if (string.Equals(chatRow.Id, chatId, StringComparison.Ordinal))
			{
				chatId = data.LastChat;
				visibleTurns = 40;
				RenderTranscript(false);
			}
			RefreshChats();
			UpdateChatHeader();
		}
		catch (Exception ex)
		{
			System.Windows.MessageBox.Show(Window, ex.Message, "无法删除", MessageBoxButton.OK, MessageBoxImage.Exclamation);
		}
	}

	private void RefreshChats()
	{
		string text = chatSearch.Text.Trim();
		List<ChatRow> list = new List<ChatRow>();
		foreach (AgentChat chat in data.Chats)
		{
			if (text.Length <= 0 || Matches(chat, text))
			{
				list.Add(new ChatRow
				{
					Id = chat.Id,
					Title = (chat.Title ?? "未命名对话"),
					Meta = ChatMetaText(chat),
					Group = GroupFor(chat)
				});
			}
		}
		refreshing = true;
		ListCollectionView listCollectionView = new ListCollectionView(list);
		listCollectionView.GroupDescriptions.Add(new PropertyGroupDescription("Group"));
		chats.ItemsSource = listCollectionView;
		chats.SelectedItem = list.FirstOrDefault((ChatRow row) => row.Id == chatId);
		refreshing = false;
		bool flag = list.Count == 0;
		chatListEmpty.Text = ((text.Length > 0 && flag) ? "没有匹配的对话。" : "还没有对话，点「新对话」开始。");
		chatListEmpty.Visibility = ((!flag) ? Visibility.Collapsed : Visibility.Visible);
		chatListEmpty.Margin = new Thickness(4.0, (text.Length > 0) ? 4 : 18, 4.0, 4.0);
	}

	private bool Matches(AgentChat chat, string query)
	{
		if ((chat.Title ?? "").IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
		{
			return true;
		}
		foreach (AgentTurn turn in chat.Turns)
		{
			if ((turn.Request ?? "").IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
			{
				return true;
			}
			if ((turn.Reply ?? "").IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
			{
				return true;
			}
		}
		return false;
	}

	private static string ChatMetaText(AgentChat chat)
	{
		int count = chat.Turns.Count;
		long num = chat.UpdatedAt;
		if (num == 0 && count > 0)
		{
			num = chat.Turns[count - 1].CreatedAt;
		}
		string text = AgentTranscript.Stamp(num);
		if (text.Length <= 0)
		{
			return count + " 轮";
		}
		return count + " 轮 · " + text;
	}

	private static string GroupFor(AgentChat chat)
	{
		long num = chat.UpdatedAt;
		if (num == 0 && chat.Turns.Count > 0)
		{
			num = chat.Turns[chat.Turns.Count - 1].CreatedAt;
		}
		if (num == 0)
		{
			num = chat.CreatedAt;
		}
		if (num == 0)
		{
			return "更早";
		}
		DateTime dateTime = new DateTime(num).ToLocalTime();
		if (dateTime.Date == DateTime.Today)
		{
			return "今天";
		}
		if (dateTime.Date == DateTime.Today.AddDays(-1.0))
		{
			return "昨天";
		}
		if (dateTime.Date > DateTime.Today.AddDays(-7.0))
		{
			return "最近 7 天";
		}
		return "更早";
	}

	private void UpdateChatHeader()
	{
		AgentChat agentChat = CurrentChat();
		chatTitle.Text = ((agentChat == null) ? "新对话" : (agentChat.Title ?? "新对话"));
		string text = (settings.EnableModel ? ("模型 " + settings.ModelName) : "未启用模型");
		chatMeta.Text = ((agentChat == null) ? text : (ChatMetaText(agentChat) + " · " + text));
	}

	private void ApplyLayout()
	{
		double num = ((Window.ActualWidth > 0.0) ? Window.ActualWidth : Window.Width);
		bool flag = num < 940.0;
		if (flag != compact)
		{
			compact = flag;
			sidebarVisible = !flag;
		}
		sidebarToggle.Visibility = ((!flag) ? Visibility.Collapsed : Visibility.Visible);
		ApplySidebar();
		UpdateInput();
	}

	private void ApplySidebar()
	{
		sidebarColumn.Width = new GridLength(sidebarVisible ? 256 : 0);
		sidebar.Visibility = ((!sidebarVisible) ? Visibility.Collapsed : Visibility.Visible);
	}

	private void ChooseThinking()
	{
		System.Windows.Controls.ContextMenu contextMenu = new System.Windows.Controls.ContextMenu();
		contextMenu.PlacementTarget = thinkingButton;
		contextMenu.Placement = PlacementMode.Top;
		System.Windows.Controls.ContextMenu contextMenu2 = contextMenu;
		AddMenuAction(contextMenu2, "沿用默认 · " + DeepSeekThinking.Label(settings.DeepSeekEffort), delegate
		{
			SetEffort(null);
		});
		contextMenu2.Items.Add(new Separator());
		string[] levels = DeepSeekThinking.Levels;
		foreach (string level in levels)
		{
			string title = DeepSeekThinking.Label(level);
			Action action = delegate
			{
				SetEffort(level);
			};
			System.Windows.Controls.MenuItem menuItem = AddMenuAction(contextMenu2, title, action);
			menuItem.IsCheckable = true;
			menuItem.IsChecked = nextEffort == level;
		}
		thinkingButton.ContextMenu = contextMenu2;
		contextMenu2.IsOpen = true;
	}

	private void SetEffort(string level)
	{
		nextEffort = level;
		UpdateInput();
	}

	private void ChooseStudyMode()
	{
		System.Windows.Controls.ContextMenu contextMenu = new System.Windows.Controls.ContextMenu();
		contextMenu.PlacementTarget = studyModeButton;
		contextMenu.Placement = PlacementMode.Top;
		System.Windows.Controls.ContextMenu contextMenu2 = contextMenu;
		string[] modes = StudyPlan.Modes;
		foreach (string text in modes)
		{
			string value = text;
			System.Windows.Controls.MenuItem menuItem = AddMenuAction(contextMenu2, text, delegate
			{
				studyMode = value;
				UpdateInput();
			});
			menuItem.IsCheckable = true;
			menuItem.IsChecked = StudyPlan.NormalizeMode(studyMode) == text;
			object toolTip;
			switch (text)
			{
			default:
				toolTip = "先给问题，再对照参考答案";
				break;
			case "费曼":
				toolTip = "请你用自己的话讲，指出缺口";
				break;
			case "自测":
				toolTip = "只出一道题，等作答后再点评";
				break;
			case "讲解":
				toolTip = "一次只讲一个点，最后提一个检查问题";
				break;
			}
			menuItem.ToolTip = toolTip;
		}
		studyModeButton.ContextMenu = contextMenu2;
		contextMenu2.IsOpen = true;
	}

	private bool CanStartGuide()
	{
		if (busy || !settings.EnableGuidanceShortcuts)
		{
			return false;
		}
		if (settings.EnableModel)
		{
			return true;
		}
		OpenSettings(true);
		return false;
	}

	private void ResumeStudy()
	{
		if (CanStartGuide())
		{
			string modelTarget;
			try
			{
				modelTarget = ModelConnection.IdentityFor(ModelSession.Endpoint(settings), settings.ModelName);
			}
			catch (ArgumentException ex)
			{
				ShowSendFailure(ex.Message);
				return;
			}
			data = agent.Load();
			AgentChat agentChat = LocalAgent.LatestGuidedChat(data, modelTarget);
			if (agentChat != null)
			{
				SwitchChat(agentChat.Id);
			}
			RefreshChats();
			RenderTranscript(true);
			ClearFailure();
			if (string.IsNullOrWhiteSpace(input.Text))
			{
				guidanceToggle.IsChecked = true;
			}
			else
			{
				SetComposerNotice("这段对话有草稿。处理后，点「学习指导」可继续。");
			}
			input.Focus();
		}
	}

	private void SetComposerNotice(string notice)
	{
		composerNotice.Text = notice ?? "";
		composerNotice.Visibility = ((notice == null) ? Visibility.Collapsed : Visibility.Visible);
		if (noticeTimer == null)
		{
			noticeTimer = new DispatcherTimer
			{
				Interval = TimeSpan.FromSeconds(4.5)
			};
			noticeTimer.Tick += delegate
			{
				noticeTimer.Stop();
				SetComposerNotice(null);
			};
		}
		noticeTimer.Stop();
		if (notice != null)
		{
			noticeTimer.Start();
		}
	}

	private void NewChat()
	{
		if (!busy)
		{
			SwitchChat(null);
			RefreshChats();
			RenderTranscript(false);
			input.Focus();
		}
	}

	private void SwitchChat(string nextChatId)
	{
		ResetSendOptions();
		ClearFailure();
		SetComposerNotice(null);
		if (!(chatId == nextChatId))
		{
			if (input.Text.Length > 0)
			{
				inactiveDrafts[chatId ?? string.Empty] = input.Text;
			}
			chatId = nextChatId;
			visibleTurns = 40;
			string key = chatId ?? string.Empty;
			string value;
			inactiveDrafts.TryGetValue(key, out value);
			inactiveDrafts.Remove(key);
			SetComposerText(value ?? string.Empty);
		}
	}

	private void SetComposerText(string text)
	{
		bool isUndoEnabled = input.IsUndoEnabled;
		input.IsUndoEnabled = false;
		input.Text = text;
		input.CaretIndex = text.Length;
		input.IsUndoEnabled = isUndoEnabled;
	}

	private void UpdateInput()
	{
		bool flag = guidanceToggle.IsChecked == true;
		bool flag2 = attachToggle.IsChecked == true;
		bool flag3 = string.IsNullOrWhiteSpace(input.Text);
		bool flag4 = !busy && (flag || !flag3);
		sendButton.IsEnabled = busy || flag4;
		sendButton.Style = (Style)Window.FindResource(busy ? "StopButton" : "PrimaryButton");
		sendButton.Content = (busy ? "停止" : "发送");
		AutomationProperties.SetName(sendButton, busy ? "停止生成" : "发送");
		inputHint.Visibility = ((flag || flag2 || !string.IsNullOrEmpty(input.Text)) ? Visibility.Collapsed : Visibility.Visible);
		consentRow.Visibility = ((!flag) ? Visibility.Collapsed : Visibility.Visible);
		guidanceConsent.Text = "本轮将向已配置模型发送最多 3 段近期相关本地资料。";
		guidanceEmptyHint.Visibility = ((!flag || !flag3) ? Visibility.Collapsed : Visibility.Visible);
		cancelGuidance.Visibility = ((!flag) ? Visibility.Collapsed : Visibility.Visible);
		AutomationProperties.SetHelpText(guidanceToggle, flag ? guidanceConsent.Text : string.Empty);
		AutomationProperties.SetHelpText(input, (flag && flag3) ? guidanceEmptyHint.Text : string.Empty);
		bool isEnabled = !busy && settings.EnableModel;
		guidanceToggle.IsEnabled = isEnabled;
		attachToggle.IsEnabled = isEnabled;
		cancelGuidance.IsEnabled = isEnabled;
		thinkingButton.Visibility = ((!settings.EnableModel || !DeepSeekThinking.Supports(settings.ApiBase)) ? Visibility.Collapsed : Visibility.Visible);
		thinkingButton.IsEnabled = !busy;
		string text = DeepSeekThinking.Label(nextEffort ?? settings.DeepSeekEffort);
		thinkingButton.Content = ((nextEffort == null) ? "思考 · " : "本次思考 · ") + text + " ▾";
		thinkingButton.ToolTip = ((nextEffort == null) ? ("默认思考强度 · " + text) : ("仅本条消息 · " + text));
		AutomationProperties.SetName(thinkingButton, (string)thinkingButton.Content + ((nextEffort == null) ? "，默认" : "，仅本条"));
		studyModeButton.Visibility = ((!flag || !settings.EnableModel) ? Visibility.Collapsed : Visibility.Visible);
		studyModeButton.IsEnabled = !busy && settings.EnableModel;
		voiceButton.IsEnabled = !busy;
		voiceButton.Content = ((voiceInput != null && voiceInput.Listening) ? "聆听中…" : "语音");
		studyModeButton.Content = "模式 · " + StudyPlan.NormalizeMode(studyMode) + " ▾";
		studyModeButton.ToolTip = "本轮学习模式：讲解、自测、费曼或复习";
		AutomationProperties.SetName(studyModeButton, "本轮学习模式 " + StudyPlan.NormalizeMode(studyMode));
		charCount.Text = input.Text.Length + " / 2000";
		bool flag5 = compact;
		Get<System.Windows.Controls.Button>("LocalToolsButton").Visibility = ((flag5 || !settings.EnableLocalTools) ? Visibility.Collapsed : Visibility.Visible);
		Get<System.Windows.Controls.Button>("MemoryButton").Visibility = (flag5 ? Visibility.Collapsed : Visibility.Visible);
		Get<System.Windows.Controls.Button>("MoreButton").Visibility = ((!flag5) ? Visibility.Collapsed : Visibility.Visible);
		sendingStatus.Visibility = ((!busy) ? Visibility.Collapsed : Visibility.Visible);
		if (busy)
		{
			sendingStatus.Text = "正在运行 · 可点「停止」或按 Esc 结束";
		}
	}

	private void ResetSendOptions()
	{
		nextEffort = null;
		guidanceToggle.IsChecked = false;
		attachToggle.IsChecked = false;
		sendLocalSources.IsChecked = false;
		UpdateInput();
	}

	private async Task Send()
	{
		if (busy)
		{
			StopRun();
			return;
		}
		string request = input.Text;
		bool guided = guidanceToggle.IsChecked == true;
		bool sources = attachToggle.IsChecked == true || sendLocalSources.IsChecked;
		if (string.IsNullOrWhiteSpace(request))
		{
			if (!guided)
			{
				return;
			}
			request = "继续上次学习";
		}
		ClearFailure();
		ModelConnection connection;
		try
		{
			if (!settings.EnableModel)
			{
				throw new InvalidOperationException("请在「设置 → 模型接口」启用模型回复并保存。");
			}
			connection = settingsStore.Model.Connect(settings, null, nextEffort);
		}
		catch (MissingModelKeyException)
		{
			ShowFailure("缺少 API 密钥 · 打开模型设置", null, true);
			return;
		}
		catch (ArgumentException ex2)
		{
			ShowSendFailure(ex2.Message);
			return;
		}
		catch (InvalidOperationException ex3)
		{
			ShowSendFailure(ex3.Message);
			return;
		}
		string current = chatId;
		string modelLabel = connection.ModelName;
		if (voiceInput != null && voiceInput.Listening)
		{
			voiceInput.Stop();
		}
		ResetSendOptions();
		SetComposerNotice(null);
		SetBusy(true);
		runCancellation = new CancellationTokenSource();
		CancellationToken cancellation = runCancellation.Token;
		UIElement bubble = renderer.PendingBubble(request);
		messages.Children.Add(bubble);
		pendingUi.Add(bubble);
		AgentTranscript.LiveRun live = renderer.BeginRun(modelLabel);
		messages.Children.Add(live.Element);
		pendingUi.Add(live.Element);
		ScrollToEnd();
		Action<AgentStep> progress = delegate(AgentStep step)
		{
			if (!Window.Dispatcher.HasShutdownStarted)
			{
				Window.Dispatcher.BeginInvoke((Action)delegate
				{
					if (busy)
					{
						live.AddStep(step);
					}
				});
			}
		};
		AgentData updated = null;
		Exception problem = null;
		try
		{
			updated = await Task.Run(() => (!guided) ? agent.AskModel(current, request, connection, sources, progress, cancellation, settings.EnableGuidanceShortcuts) : agent.AskGuided(current, request, connection, studyMode, progress, cancellation)).ConfigureAwait(false);
		}
		catch (Exception ex4)
		{
			problem = ex4;
		}
		if (Window.Dispatcher.HasShutdownStarted)
		{
			return;
		}
		await Window.Dispatcher.InvokeAsync(delegate
		{
			try
			{
				if (problem is OperationCanceledException)
				{
					ClearPendingUi();
					SetComposerNotice("已停止本轮生成，输入已保留。");
				}
				else if (problem != null)
				{
					LogRunFailure(problem);
					ClearPendingUi();
					ShowSendFailure((problem is InvalidOperationException || problem is ArgumentException) ? problem.Message : "请检查模型连接和工作台数据目录是否可访问，再试一次。");
				}
				else
				{
					data = updated;
					if (chatId != data.LastChat)
					{
						visibleTurns = 40;
					}
					chatId = data.LastChat;
					pendingUi.Clear();
					SetComposerText(string.Empty);
					RefreshChats();
					RenderTranscript(true);
				}
			}
			catch (Exception)
			{
				ClearPendingUi();
				ShowFailure("查看显示问题", "消息已保存。请重新打开该对话查看回复。");
			}
			finally
			{
				SetBusy(false);
				ReleaseRun();
				if (Window.IsActive)
				{
					input.Focus();
				}
			}
		}).Task.ConfigureAwait(false);
	}

	private static void LogReminder(string message)
	{
		try
		{
			File.AppendAllText(Path.Combine(Path.GetTempPath(), "PersonalWorkbench-reminder.log"), DateTime.Now.ToString("s") + " " + message + "\r\n");
		}
		catch (IOException)
		{
		}
		catch (UnauthorizedAccessException)
		{
		}
	}

	private static void LogRunFailure(Exception error)
	{
		try
		{
			File.AppendAllText(Path.Combine(Path.GetTempPath(), "PersonalWorkbench-run.log"), string.Concat(DateTime.Now.ToString("s"), "\r\n", error, "\r\n\r\n"), Encoding.UTF8);
		}
		catch (IOException)
		{
		}
		catch (UnauthorizedAccessException)
		{
		}
	}

	private void StopRun()
	{
		if (runCancellation != null)
		{
			try
			{
				runCancellation.Cancel();
			}
			catch (ObjectDisposedException)
			{
				return;
			}
			if (sendingStatus.Visibility == Visibility.Visible)
			{
				sendingStatus.Text = "正在停止…";
			}
		}
	}

	private void ReleaseRun()
	{
		if (runCancellation != null)
		{
			runCancellation.Dispose();
			runCancellation = null;
		}
	}

	private void ClearPendingUi()
	{
		foreach (UIElement item in pendingUi)
		{
			messages.Children.Remove(item);
		}
		pendingUi.Clear();
	}

	private async void RetryLatest()
	{
		if (busy)
		{
			return;
		}
		AgentChat chat = CurrentChat();
		if (chat != null && chat.Turns.Count != 0)
		{
			AgentTurn last = chat.Turns[chat.Turns.Count - 1];
			if (!string.IsNullOrEmpty(last.Request))
			{
				SetComposerText(last.Request);
				guidanceToggle.IsChecked = last.Action == "学习指导";
				attachToggle.IsChecked = false;
				await Send();
			}
		}
	}

	private void ShowSendFailure(string detail)
	{
		ShowFailure("发送失败 · 查看详情", "输入已保留。" + detail);
	}

	private void ShowFailure(string caption, string detail, bool openModelSettings = false)
	{
		failureMessage = detail;
		missingModelKey = openModelSettings;
		failureDetails.Content = caption;
		failureDetails.Visibility = Visibility.Visible;
	}

	private void ClearFailure()
	{
		failureDetails.Visibility = Visibility.Collapsed;
		failureMessage = null;
		missingModelKey = false;
	}

	private void SetBusy(bool now)
	{
		busy = now;
		string[] array =
		{
			"NewChat", "KnowledgeButton", "SettingsButton", "MemoryButton", "MoreButton", "StudyButton", "LocalToolsButton",
			"SidebarToggle"
		};
		foreach (string name in array)
		{
			System.Windows.Controls.Button button = Get<System.Windows.Controls.Button>(name);
			if (button != null)
			{
				button.IsEnabled = !now;
			}
		}
		chats.IsEnabled = !now;
		input.IsReadOnly = now;
		UpdateInput();
		ScrollToEnd();
	}

	private void RenderTranscript(bool scrollToEnd)
	{
		messages.Children.Clear();
		pendingUi.Clear();
		emptyHost = null;
		AgentChat agentChat = CurrentChat();
		List<AgentTurn> turns = ((agentChat == null) ? new List<AgentTurn>() : agentChat.Turns.Where((AgentTurn turn) => !string.IsNullOrEmpty(turn.ModelTarget) || turn.Action == "模型回复" || (turn.Steps != null && turn.Steps.Length > 0)).ToList());
		ScrollViewer scrollViewer = Get<ScrollViewer>("Transcript");
		scrollViewer.VerticalScrollBarVisibility = ((turns.Count != 0) ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled);
		if (turns.Count == 0)
		{
			messages.Children.Add(EmptyState());
		}
		else
		{
			if (turns.Count > visibleTurns)
			{
				int num = turns.Count - visibleTurns;
				System.Windows.Controls.Button more = new System.Windows.Controls.Button
				{
					Content = "显示更早的 " + num + " 条",
					HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
					Style = (Style)Window.FindResource("GhostButton"),
					Margin = new Thickness(0.0, 0.0, 0.0, 16.0)
				};
				more.Click += delegate
				{
					ShowEarlierTurns(more, turns);
				};
				messages.Children.Add(more);
			}
			int num2 = Math.Max(0, turns.Count - visibleTurns);
			for (int i = num2; i < turns.Count; i++)
			{
				messages.Children.Add(renderer.RenderTurn(turns[i], i == turns.Count - 1));
			}
		}
		UpdateChatHeader();
		if (scrollToEnd)
		{
			ScrollToEnd();
		}
	}

	private void ShowEarlierTurns(System.Windows.Controls.Button more, List<AgentTurn> turns)
	{
		ScrollViewer scrollViewer = Get<ScrollViewer>("Transcript");
		scrollViewer.UpdateLayout();
		double offset = scrollViewer.VerticalOffset;
		UIElement uIElement = messages.Children.Cast<UIElement>().Skip(1).FirstOrDefault((UIElement child) => child.TranslatePoint(new System.Windows.Point(0.0, child.RenderSize.Height), messages).Y > offset) ?? messages.Children[messages.Children.Count - 1];
		double y = uIElement.TranslatePoint(default(System.Windows.Point), messages).Y;
		int num = turns.Count - visibleTurns;
		visibleTurns += 40;
		int num2 = Math.Max(0, turns.Count - visibleTurns);
		if (num2 == 0)
		{
			messages.Children.Remove(more);
		}
		else
		{
			more.Content = "显示更早的 " + num2 + " 条";
		}
		int num3 = ((num2 != 0) ? 1 : 0);
		for (int i = num2; i < num; i++)
		{
			messages.Children.Insert(num3++, renderer.RenderTurn(turns[i], false));
		}
		scrollViewer.UpdateLayout();
		double y2 = uIElement.TranslatePoint(default(System.Windows.Point), messages).Y;
		scrollViewer.ScrollToVerticalOffset(offset + y2 - y);
	}

	private UIElement EmptyState()
	{
		Grid grid = new Grid();
		grid.MinHeight = Math.Max(320.0, Get<ScrollViewer>("Transcript").ViewportHeight - 96.0);
		grid.VerticalAlignment = VerticalAlignment.Center;
		Grid grid2 = (emptyHost = grid);
		StackPanel stackPanel = new StackPanel();
		stackPanel.MaxWidth = 620.0;
		stackPanel.HorizontalAlignment = System.Windows.HorizontalAlignment.Center;
		stackPanel.VerticalAlignment = VerticalAlignment.Center;
		StackPanel stackPanel2 = stackPanel;
		TextBlock textBlock = Text("个人工作台 · 本机知识库", 11.5, "Faint", Window);
		textBlock.FontWeight = FontWeights.SemiBold;
		stackPanel2.Children.Add(textBlock);
		TextBlock textBlock2 = Text("先问一个问题", 25.0, "Ink", Window);
		textBlock2.FontWeight = FontWeights.SemiBold;
		textBlock2.Margin = new Thickness(0.0, 8.0, 0.0, 6.0);
		stackPanel2.Children.Add(textBlock2);
		TextBlock textBlock3 = Text("我会先查本机资料再回答，每一步都能看到出处；也可以接着上次的学习断点继续。", 13.5, "Muted", Window);
		textBlock3.LineHeight = 22.0;
		textBlock3.Margin = new Thickness(0.0, 0.0, 0.0, 22.0);
		stackPanel2.Children.Add(textBlock3);
		stackPanel2.Children.Add(Suggestion("继续上次学习", "回到最近一次导学对话", delegate
		{
			ResumeStudy();
		}, Window));
		stackPanel2.Children.Add(Suggestion("查资料 · RFM", "在本机知识库检索出处", delegate
		{
			SetComposerText("查资料 RFM");
			input.Focus();
			UpdateInput();
		}, Window));
		stackPanel2.Children.Add(Suggestion("今天待办", "查看今天和逾期事项", OpenLocalTools, Window));
		string value = (settings.EnableModel ? ("模型 · " + settings.ModelName + " · Ctrl+K 打开知识树") : "模型未启用 · 在「设置 → 模型接口」配置后开始对话");
		TextBlock textBlock4 = Text(value, 11.5, "Faint", Window);
		textBlock4.Margin = new Thickness(2.0, 14.0, 0.0, 0.0);
		stackPanel2.Children.Add(textBlock4);
		grid2.Children.Add(stackPanel2);
		return grid2;
	}

	private static UIElement Suggestion(string title, string detail, Action action, Window scope)
	{
		StackPanel stackPanel = new StackPanel();
		stackPanel.Children.Add(Text(title, 13.5, "Ink", scope));
		stackPanel.Children.Add(Text(detail, 11.5, "Muted", scope));
		Grid grid = new Grid();
		grid.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = new GridLength(1.0, GridUnitType.Star)
		});
		grid.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = GridLength.Auto
		});
		grid.Children.Add(stackPanel);
		TextBlock textBlock = Text("›", 18.0, "Faint", scope);
		textBlock.VerticalAlignment = VerticalAlignment.Center;
		textBlock.Margin = new Thickness(10.0, 0.0, 0.0, 0.0);
		Grid.SetColumn(textBlock, 1);
		grid.Children.Add(textBlock);
		System.Windows.Controls.Button button = new System.Windows.Controls.Button();
		button.Content = grid;
		button.HorizontalContentAlignment = System.Windows.HorizontalAlignment.Stretch;
		button.Background = (System.Windows.Media.Brush)scope.FindResource("Surface");
		button.BorderBrush = (System.Windows.Media.Brush)scope.FindResource("Line");
		button.Padding = new Thickness(12.0, 8.0, 12.0, 8.0);
		button.Margin = new Thickness(0.0, 0.0, 0.0, 8.0);
		button.MinHeight = 48.0;
		System.Windows.Controls.Button button2 = button;
		button2.Click += delegate
		{
			action();
		};
		AutomationProperties.SetName(button2, title);
		return button2;
	}

	private void UpdateEmptyHost()
	{
		if (emptyHost != null)
		{
			emptyHost.MinHeight = Math.Max(320.0, Get<ScrollViewer>("Transcript").ViewportHeight - 96.0);
		}
	}

	private void ScrollToEnd()
	{
		ScrollViewer transcript = Get<ScrollViewer>("Transcript");
		Window.Dispatcher.BeginInvoke((Action)delegate
		{
			transcript.UpdateLayout();
			transcript.ScrollToEnd();
		}, DispatcherPriority.ApplicationIdle);
	}

	private void OpenKnowledgeNode(string node)
	{
		if (!busy)
		{
			OpenKnowledge(node);
		}
	}

	private void OpenKnowledge(string node)
	{
		try
		{
			Window window = WorkbenchView.Load(Path.Combine(desktop, "KnowledgeTree.xaml"));
			window.Owner = Window;
			KnowledgeBrowser knowledgeBrowser = new KnowledgeBrowser(window, catalog, bookmark, settingsStore, settings, indexDirectory, Path.Combine(desktop, "Settings.xaml"), node);
			window.ShowDialog();
			if (knowledgeBrowser.Settings != settings)
			{
				ApplySettings(knowledgeBrowser.Settings);
				return;
			}
			guidanceToggle.IsChecked = false;
			attachToggle.IsChecked = false;
		}
		catch (Exception ex)
		{
			LogRunFailure(ex);
			System.Windows.MessageBox.Show(Window, "无法打开知识库。\r\n" + ex.Message, "个人工作台", MessageBoxButton.OK, MessageBoxImage.Exclamation);
		}
	}

	private void OpenLocalTools()
	{
		new LocalToolsDialog(Window, Path.Combine(desktop, "LocalTools.xaml"), agent, (Window owner, AgentSource source) => renderer.SourceCard(source, owner)).ShowDialog();
	}

	private void OpenStudyHub(int section = 0)
	{
		if (!busy)
		{
			StudyHubDialog studyHubDialog = new StudyHubDialog(Window, Path.Combine(desktop, "StudyHub.xaml"), agent, StartStudy, StudyArchive.DefaultPath(catalog.CurrentKnowledgeDirectory), section);
			studyHubDialog.ShowDialog();
			data = agent.Load();
			UpdateInput();
			UpdateChatHeader();
			RefreshReviewReminder();
		}
	}

	private int CurrentDue()
	{
		return StudyPlan.DueCount(agent.Learning(data), DateTime.UtcNow.Ticks);
	}

	private void RefreshReviewReminder()
	{
		if (reviewReminder == null)
		{
			return;
		}
		int num = CurrentDue();
		if (num == 0)
		{
			dismissedDue = 0;
			notifiedDue = 0;
		}
		if (!settings.EnableReviewReminder || num <= 0 || num <= dismissedDue)
		{
			reviewReminder.Visibility = Visibility.Collapsed;
			if (reviewNotify != null)
			{
				reviewNotify.Visible = false;
			}
			return;
		}
		reviewReminderText.Text = "有 " + num + " 张复习卡到期。先回忆，再看答案。";
		reviewReminder.Visibility = Visibility.Visible;
		if (reviewNotify != null)
		{
			reviewNotify.Visible = true;
		}
		if (!Window.IsActive || Window.WindowState == WindowState.Minimized)
		{
			ShowReviewBalloon(num);
		}
	}

	private void ShowReviewBalloon(int due)
	{
		if (due > notifiedDue)
		{
			if (reviewNotify == null)
			{
				EnsureTrayIcon();
			}
			if (reviewNotify != null)
			{
				reviewNotify.ShowBalloonTip(6000, "复习卡到期", "有 " + due + " 张卡到期，点这里去复习。", ToolTipIcon.Info);
				notifiedDue = due;
			}
		}
	}

	private void EnsureTrayIcon()
	{
		if (reviewNotify != null)
		{
			return;
		}
		try
		{
			reviewNotify = new NotifyIcon
			{
				Icon = SystemIcons.Information,
				Text = "个人工作台",
				Visible = true
			};
			reviewNotify.BalloonTipClicked += delegate
			{
				RestoreWindow();
				OpenStudyHub(1);
			};
			reviewNotify.DoubleClick += delegate
			{
				RestoreWindow();
			};
			ContextMenuStrip contextMenuStrip = new ContextMenuStrip();
			contextMenuStrip.Items.Add("打开工作台", null, delegate
			{
				RestoreWindow();
			});
			contextMenuStrip.Items.Add("去复习", null, delegate
			{
				RestoreWindow();
				OpenStudyHub(1);
			});
			contextMenuStrip.Items.Add(new ToolStripSeparator());
			contextMenuStrip.Items.Add("退出", null, delegate
			{
				Window.Close();
			});
			reviewNotify.ContextMenuStrip = contextMenuStrip;
		}
		catch (Exception)
		{
			reviewNotify = null;
		}
	}

	private void RestoreWindow()
	{
		if (Window.WindowState == WindowState.Minimized)
		{
			Window.WindowState = WindowState.Normal;
		}
		Window.Show();
		Window.Activate();
	}

	private void ToggleVoice()
	{
		if (busy)
		{
			return;
		}
		if (voiceInput == null)
		{
			voiceInput = new VoiceInput();
			voiceInput.Recognized += delegate(string text)
			{
				Window.Dispatcher.BeginInvoke((Action)delegate
				{
					AppendDictation(text);
				});
			};
			voiceInput.Failed += delegate(string message)
			{
				Window.Dispatcher.BeginInvoke((Action)delegate
				{
					SetComposerNotice(message);
					UpdateInput();
				});
			};
			voiceInput.StateChanged += delegate
			{
				Window.Dispatcher.BeginInvoke(new Action(UpdateInput));
			};
		}
		if (voiceInput.Listening)
		{
			voiceInput.Stop();
		}
		else
		{
			voiceInput.Start();
			SetComposerNotice("正在听，请说一句话…");
		}
		UpdateInput();
	}

	private void AppendDictation(string text)
	{
		if (!string.IsNullOrWhiteSpace(text))
		{
			string text2 = ((input.Text.Length > 0 && !input.Text.EndsWith(" ", StringComparison.Ordinal) && !input.Text.EndsWith("\n", StringComparison.Ordinal)) ? " " : "");
			int caretIndex = input.CaretIndex;
			input.Text = input.Text.Insert(caretIndex, text2 + text);
			input.CaretIndex = caretIndex + text2.Length + text.Length;
			input.Focus();
			SetComposerNotice("已识别：" + text);
		}
	}

	private void StartStudy(string mode, string prompt)
	{
		if (!busy)
		{
			studyMode = StudyPlan.NormalizeMode(mode);
			bool flag = string.IsNullOrEmpty(prompt) && !string.IsNullOrWhiteSpace(input.Text);
			if (!string.IsNullOrEmpty(prompt))
			{
				SetComposerText(prompt);
			}
			guidanceToggle.IsChecked = true;
			UpdateInput();
			input.Focus();
			SetComposerNotice(flag ? "已进入学习模式，输入框里的草稿已保留。" : (string.IsNullOrEmpty(prompt) ? "已进入学习模式，发送后从当前断点继续。" : "复习题已放入输入框，作答后发送。"));
		}
	}

	private void RecordPractice(AgentTurn turn)
	{
		if (turn == null)
		{
			return;
		}
		LearnerProfile profile = StudyPlan.ProfileOf(agent.Learning(data));
		PracticeRecord draft = BuildPracticeDraft(turn, profile);
		PracticeDialog practiceDialog = new PracticeDialog(Window, profile, draft);
		practiceDialog.ShowDialog();
		if (!practiceDialog.Saved)
		{
			return;
		}
		try
		{
			data = agent.SavePractice(practiceDialog.Practice, practiceDialog.CreateCard);
			RefreshReviewReminder();
			SetComposerNotice(practiceDialog.CreateCard ? "已记录练习，并加入复习卡。" : "已记录练习。");
		}
		catch (Exception ex)
		{
			System.Windows.MessageBox.Show(Window, "无法保存练习记录。\r\n" + ex.Message, "学习中心", MessageBoxButton.OK, MessageBoxImage.Exclamation);
		}
	}

	private PracticeRecord BuildPracticeDraft(AgentTurn turn, LearnerProfile profile)
	{
		AgentChat agentChat = CurrentChat();
		int num = ((agentChat == null) ? (-1) : agentChat.Turns.IndexOf(turn));
		AgentTurn agentTurn = ((num > 0) ? agentChat.Turns[num - 1] : null);
		string text = ((!string.IsNullOrEmpty(turn.GuidedAsked)) ? turn.GuidedAsked : ((agentTurn != null && agentTurn.Action == "学习指导" && !string.IsNullOrEmpty(agentTurn.GuidedQuestion)) ? agentTurn.GuidedQuestion : ((!string.IsNullOrEmpty(turn.GuidedQuestion)) ? turn.GuidedQuestion : turn.Request)));
		string text2 = ((!string.IsNullOrEmpty(turn.GuidedTopic)) ? turn.GuidedTopic : ((agentTurn != null) ? agentTurn.GuidedTopic : ""));
		PracticeRecord practiceRecord = new PracticeRecord();
		practiceRecord.Subject = InferSubject(profile, (text2 ?? "") + " " + (turn.Request ?? "") + " " + (text ?? ""));
		practiceRecord.Topic = text2 ?? "";
		practiceRecord.Dimension = "解释";
		practiceRecord.Mode = StudyPlan.NormalizeMode(studyMode);
		practiceRecord.Question = text ?? "";
		practiceRecord.Answer = turn.Request ?? "";
		practiceRecord.Reference = turn.Reply ?? "";
		practiceRecord.Outcome = "NOT_ASSESSED";
		practiceRecord.Hint = "无";
		practiceRecord.Source = ((turn.Sources != null && turn.Sources.Length > 0) ? turn.Sources[0].Title : "");
		practiceRecord.DurationMs = turn.DurationMs;
		return practiceRecord;
	}

	private static string InferSubject(LearnerProfile profile, string text)
	{
		string text2 = text ?? "";
		string text3 = null;
		if (HasAny(text2, "去重", "清洗", "Pandas", "pandas", "薪资", "岗位", "Python", "processor"))
		{
			text3 = "Python 后端与数据清洗";
		}
		else if (HasAny(text2, "FastAPI", "Pydantic", "CareerProof", "careerproof", "接口", "校验", "引用"))
		{
			text3 = "后端接口与 AI 校验";
		}
		else if (HasAny(text2, "面试", "简历", "口述", "求职"))
		{
			text3 = "求职面试表达";
		}
		else if (HasAny(text2, "极限", "无穷小", "导数", "积分", "泰勒", "数学"))
		{
			text3 = "考研数学一／二";
		}
		else if (HasAny(text2, "408", "二叉树", "TCP", "进程", "存储", "网络"))
		{
			text3 = "408 计算机基础";
		}
		else if (HasAny(text2, "Agent", "RAG", "检索", "工具调用", "MCP"))
		{
			text3 = "Agent 开发与 RAG";
		}
		if (text3 != null)
		{
			foreach (StudySubject subject in profile.Subjects)
			{
				if (subject.Name == text3)
				{
					return text3;
				}
			}
		}
		if (profile.Subjects.Count <= 0)
		{
			return "未分类";
		}
		return profile.Subjects[0].Name;
	}

	private static bool HasAny(string text, params string[] words)
	{
		foreach (string value in words)
		{
			if (text.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0)
			{
				return true;
			}
		}
		return false;
	}

	private void OpenMemory()
	{
		try
		{
			new InstructionsDialog(Window, Path.Combine(desktop, "Instructions.xaml"), settingsStore.Instructions).ShowDialog();
		}
		catch (Exception ex)
		{
			System.Windows.MessageBox.Show(Window, ex.Message, "无法打开助手指令", MessageBoxButton.OK, MessageBoxImage.Exclamation);
		}
	}

	private void OpenSettings(bool openModel = false)
	{
		SettingsDialog settingsDialog = new SettingsDialog(Window, Path.Combine(desktop, "Settings.xaml"), settings, settingsStore, catalog.DefaultKnowledgeDirectory, indexDirectory, openModel);
		settingsDialog.ShowDialog();
		if (settingsDialog.SavedSettings != null)
		{
			ApplySettings(settingsDialog.SavedSettings);
		}
	}

	private void ApplySettings(WorkbenchSettings current)
	{
		if (missingModelKey)
		{
			ClearFailure();
		}
		ResetSendOptions();
		bool flag = current.LargerText != settings.LargerText || current.AllowOpenOriginal != settings.AllowOpenOriginal;
		settings = current;
		renderer.UpdateSettings(current);
		catalog.UseKnowledgeDirectory(current.ResolveKnowledgeDirectory(catalog.DefaultKnowledgeDirectory));
		UpdateInput();
		RefreshReviewReminder();
		UpdateChatHeader();
		string message;
		bool flag2 = SystemReminder.Apply(current.EnableSystemReminder, current.ReminderTime, out message);
		LogReminder("apply enabled=" + current.EnableSystemReminder + " ok=" + flag2 + " err=" + message);
		if (!flag2)
		{
			SetComposerNotice("系统提醒未更新：" + message);
		}
		if (flag)
		{
			ScrollViewer scrollViewer = Get<ScrollViewer>("Transcript");
			double verticalOffset = scrollViewer.VerticalOffset;
			RenderTranscript(false);
			scrollViewer.ScrollToVerticalOffset(verticalOffset);
		}
	}
}
