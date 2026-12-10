using System.Text.Json;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace OpenDialogue;

internal sealed class MainForm : Form
{
    private readonly TextBox _url = new() { Width = 500, PlaceholderText = "Chat page URL" };
    private readonly Button _go = new() { Text = "Open" };
    private readonly TextBox _ollamaUrl = new() { Width = 165, Text = "http://172.27.81.242:11434" };
    private readonly ComboBox _model = new() { Width = 180, DropDownStyle = ComboBoxStyle.DropDown };
    private readonly Button _refreshModels = new() { Text = "Refresh models" };
    private readonly NumericUpDown _maxReplies = new() { Width = 65, Minimum = 0, Maximum = 10000, Value = 8 };
    private readonly Button _start = new() { Text = "Start Ollama conversation" };
    private readonly Button _stop = new() { Text = "Stop", Enabled = false };
    private readonly ToolStripStatusLabel _status = new() { Spring = true, TextAlign = System.Drawing.ContentAlignment.MiddleLeft };
    private readonly WebView2 _browser = new() { Dock = DockStyle.Fill };
    private readonly RichTextBox _transcript = new()
    {
        Dock = DockStyle.Fill,
        ReadOnly = true,
        BorderStyle = BorderStyle.None,
        BackColor = System.Drawing.Color.White,
        Font = new System.Drawing.Font("Segoe UI", 10F),
        DetectUrls = true
    };
    private readonly SiteProfileStore _siteProfiles = new();
    private readonly OllamaClient _ollama = new();

    private TaskCompletionSource<string>? _pendingReply;
    private CancellationTokenSource? _sessionCancellation;
    private bool _browserReady;

    public MainForm()
    {
        Text = "OpenDialogue — Ollama + browser chat";
        Width = 1320;
        Height = 900;
        MinimumSize = new System.Drawing.Size(850, 600);
        StartPosition = FormStartPosition.CenterScreen;

        BuildLayout();
        _go.Click += (_, _) => NavigateFromBar();
        _url.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; NavigateFromBar(); }
        };
        _refreshModels.Click += async (_, _) => await RefreshModelsAsync();
        _start.Click += async (_, _) => await StartConversationAsync();
        _stop.Click += (_, _) => _sessionCancellation?.Cancel();
        Shown += async (_, _) => await InitializeBrowserAsync();
        FormClosing += (_, _) =>
        {
            _sessionCancellation?.Cancel();
            _ollama.Dispose();
        };
    }

    private void BuildLayout()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(6)
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var browserRow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            WrapContents = false,
            FlowDirection = FlowDirection.LeftToRight,
            Margin = new Padding(0)
        };
        browserRow.Controls.Add(new Label { Text = "Chat", AutoSize = true, Margin = new Padding(2, 8, 4, 0) });
        browserRow.Controls.Add(_url);
        browserRow.Controls.Add(_go);

        var agentRow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            WrapContents = false,
            FlowDirection = FlowDirection.LeftToRight,
            Margin = new Padding(0)
        };
        agentRow.Controls.Add(new Label { Text = "Ollama", AutoSize = true, Margin = new Padding(2, 8, 4, 0) });
        agentRow.Controls.Add(_ollamaUrl);
        agentRow.Controls.Add(_model);
        agentRow.Controls.Add(_refreshModels);
        agentRow.Controls.Add(new Label { Text = "Replies (0 = no cap)", AutoSize = true, Margin = new Padding(8, 8, 2, 0) });
        agentRow.Controls.Add(_maxReplies);
        agentRow.Controls.Add(_start);
        agentRow.Controls.Add(_stop);

        var workspace = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Size = new System.Drawing.Size(1200, 700),
            Orientation = Orientation.Vertical,
            SplitterDistance = 420,
            FixedPanel = FixedPanel.Panel1,
            Panel1MinSize = 280,
            Panel2MinSize = 420,
            BorderStyle = BorderStyle.FixedSingle
        };
        var transcriptPanel = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1, Padding = new Padding(8) };
        transcriptPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        transcriptPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        transcriptPanel.Controls.Add(new Label
        {
            Text = "Conversation",
            Dock = DockStyle.Fill,
            Font = new System.Drawing.Font("Segoe UI", 11F, System.Drawing.FontStyle.Bold),
            TextAlign = System.Drawing.ContentAlignment.MiddleLeft
        }, 0, 0);
        transcriptPanel.Controls.Add(_transcript, 0, 1);
        workspace.Panel1.Controls.Add(transcriptPanel);
        workspace.Panel2.Controls.Add(_browser);

        var status = new StatusStrip();
        status.Items.Add(_status);
        _status.Text = "Open a chat page, sign in, then start. Ollama begins the conversation.";

        root.Controls.Add(browserRow, 0, 0);
        root.Controls.Add(agentRow, 0, 1);
        root.Controls.Add(workspace, 0, 2);
        Controls.Add(root);
        Controls.Add(status);
    }

    private async Task InitializeBrowserAsync()
    {
        try
        {
            var profile = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "OpenDialogue", "BrowserProfile");
            Directory.CreateDirectory(profile);
            var environment = await CoreWebView2Environment.CreateAsync(null, profile);
            await _browser.EnsureCoreWebView2Async(environment);
            await _browser.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(BrowserBridge.Script);
            _browser.CoreWebView2.WebMessageReceived += OnWebMessageReceived;
            _browser.CoreWebView2.NavigationCompleted += async (_, args) =>
            {
                if (args.IsSuccess)
                {
                    _status.Text = "Chat page ready. Sign in if needed; start when the conversation is open.";
                    if (Uri.TryCreate(_browser.Source?.ToString(), UriKind.Absolute, out var uri))
                    {
                        _url.Text = uri.ToString();
                        var profile = _siteProfiles.Get(uri.Host);
                        if (profile != null)
                        {
                            var json = JsonSerializer.Serialize(profile, new JsonSerializerOptions(JsonSerializerDefaults.Web));
                            await _browser.CoreWebView2.ExecuteScriptAsync(
                                $"window.__openDialogueSetProfile && window.__openDialogueSetProfile({json});");
                        }
                    }
                }
                else
                {
                    _status.Text = $"Navigation failed: {args.WebErrorStatus}";
                }
            };
            _browserReady = true;
            _status.Text = "Browser ready. Open the chat page and sign in; Ollama will start the conversation.";
            if (!string.IsNullOrWhiteSpace(_url.Text)) NavigateFromBar();
            await RefreshModelsAsync();
        }
        catch (Exception ex)
        {
            _status.Text = "WebView2 could not start: " + ex.Message;
            MessageBox.Show(this,
                "OpenDialogue needs the Microsoft Edge WebView2 Runtime.\n\n" + ex.Message,
                "Browser initialization failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private async Task RefreshModelsAsync()
    {
        try
        {
            var models = await _ollama.ListModelsAsync(_ollamaUrl.Text.Trim(), CancellationToken.None);
            var previous = _model.Text;
            _model.BeginUpdate();
            _model.Items.Clear();
            foreach (var model in models) _model.Items.Add(model);
            _model.EndUpdate();
            if (!string.IsNullOrWhiteSpace(previous)) _model.Text = previous;
            else if (models.Count > 0) _model.SelectedIndex = 0;
            _status.Text = models.Count == 0
                ? "Ollama is reachable, but no models were listed. Enter an installed model name."
                : $"Ollama ready — {models.Count} local model(s) found.";
        }
        catch (Exception ex)
        {
            _status.Text = "Ollama not detected yet. Start Ollama, then refresh models. " + ex.Message;
        }
    }

    private void NavigateFromBar()
    {
        if (!_browserReady) return;
        var address = _url.Text.Trim();
        if (address.Length == 0) return;
        if (!address.Contains("://", StringComparison.Ordinal) &&
            !address.StartsWith("about:", StringComparison.OrdinalIgnoreCase))
        {
            address = address.Contains('.') && !address.Contains(' ')
                ? "https://" + address
                : "https://www.bing.com/search?q=" + Uri.EscapeDataString(address);
        }
        try
        {
            _browser.CoreWebView2.Navigate(address);
            _status.Text = "Loading chat page…";
        }
        catch (Exception ex)
        {
            _status.Text = "Could not open page: " + ex.Message;
        }
    }

    private async Task StartConversationAsync()
    {
        if (!_browserReady)
        {
            _status.Text = "Wait for the browser to finish initializing.";
            return;
        }
        var model = _model.Text.Trim();
        if (model.Length == 0)
        {
            _status.Text = "Choose or enter an installed Ollama model first.";
            return;
        }
        var currentAddress = _browser.Source?.ToString();
        if (string.IsNullOrWhiteSpace(currentAddress) || currentAddress == "about:blank")
        {
            _status.Text = "Open the remote chat page and sign in first.";
            return;
        }
        if (_sessionCancellation != null) return;

        _sessionCancellation = new CancellationTokenSource();
        var token = _sessionCancellation.Token;
        SetRunning(true);
        try
        {
            // No app-authored system prompt or starter text: the selected Ollama
            // model receives an empty conversation and supplies its own opening turn.
            var history = new List<OllamaMessage>();
            _transcript.Clear();

            var replyCount = 0;
            while (!token.IsCancellationRequested)
            {
                _status.Text = history.Count == 0
                    ? "Ollama is starting from an empty conversation…"
                    : "Ollama is composing its next turn…";
                var outgoing = await _ollama.GenerateAsync(_ollamaUrl.Text.Trim(), model, history, token);
                history.Add(new OllamaMessage("assistant", outgoing));
                AppendTurn("Ollama", outgoing, System.Drawing.Color.FromArgb(30, 88, 150));

                _status.Text = "Sending Ollama's turn to the chat page; waiting for its reply…";
                var remoteReply = await SendAndWaitForReplyAsync(outgoing, token);
                AppendTurn("Browser AI", remoteReply, System.Drawing.Color.FromArgb(35, 125, 82));
                history.Add(new OllamaMessage("user", remoteReply));
                replyCount++;
                _status.Text = $"Round trip {replyCount} complete. Ollama is continuing…";

                var limit = (int)_maxReplies.Value;
                if (limit > 0 && replyCount >= limit)
                {
                    _status.Text = $"Stopped at the {limit}-reply test limit. Press Start to begin a new exchange.";
                    break;
                }
            }
        }
        catch (OperationCanceledException)
        {
            _status.Text = "Conversation stopped.";
        }
        catch (TimeoutException)
        {
            _status.Text = "No completed reply was detected within five minutes. The conversation is paused; check the browser pane before restarting.";
        }
        catch (Exception ex)
        {
            _status.Text = "Conversation stopped: " + ex.Message;
        }
        finally
        {
            _pendingReply?.TrySetCanceled();
            _pendingReply = null;
            _sessionCancellation?.Dispose();
            _sessionCancellation = null;
            SetRunning(false);
        }
    }

    private async Task<string> SendAndWaitForReplyAsync(string text, CancellationToken cancellationToken)
    {
        var web = _browser.CoreWebView2;
        if (web == null) throw new InvalidOperationException("Browser is not ready.");

        var completion = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pendingReply = completion;
        try
        {
            var encodedText = JsonSerializer.Serialize(text);
            var rawResult = await web.ExecuteScriptAsync($"window.__openDialogueSend && window.__openDialogueSend({encodedText});");
            if (!string.Equals(rawResult, "true", StringComparison.Ordinal))
                throw new InvalidOperationException("The page bridge could not find a chat input. Open a supported chat page and try again.");

            return await completion.Task.WaitAsync(TimeSpan.FromMinutes(5), cancellationToken);
        }
        finally
        {
            if (ReferenceEquals(_pendingReply, completion)) _pendingReply = null;
        }
    }

    private void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            using var document = JsonDocument.Parse(e.WebMessageAsJson);
            var root = document.RootElement;
            if (!root.TryGetProperty("type", out var type)) return;
            if (type.GetString() == "site-profile")
            {
                var host = root.TryGetProperty("host", out var hostValue) ? hostValue.GetString() : null;
                var composer = root.TryGetProperty("composerSelector", out var composerValue) ? composerValue.GetString() : null;
                var assistant = root.TryGetProperty("assistantSelector", out var assistantValue) ? assistantValue.GetString() : "";
                if (!string.IsNullOrWhiteSpace(host) && !string.IsNullOrWhiteSpace(composer))
                    _siteProfiles.Save(new SiteProfile(host, composer, assistant ?? ""));
                return;
            }
            if (type.GetString() != "assistant-reply") return;
            var text = root.TryGetProperty("text", out var value) ? value.GetString()?.Trim() : null;
            if (!string.IsNullOrWhiteSpace(text)) _pendingReply?.TrySetResult(text);
        }
        catch
        {
            // Ignore malformed or unrelated page messages.
        }
    }

    private void AppendTurn(string speaker, string text, System.Drawing.Color color)
    {
        _transcript.SelectionStart = _transcript.TextLength;
        _transcript.SelectionLength = 0;
        _transcript.SelectionColor = color;
        _transcript.SelectionFont = new System.Drawing.Font(_transcript.Font, System.Drawing.FontStyle.Bold);
        _transcript.AppendText(speaker + "\r\n");
        _transcript.SelectionColor = _transcript.ForeColor;
        _transcript.SelectionFont = _transcript.Font;
        _transcript.AppendText(text + "\r\n\r\n");
        _transcript.SelectionStart = _transcript.TextLength;
        _transcript.ScrollToCaret();
    }

    private void SetRunning(bool running)
    {
        _start.Enabled = !running;
        _stop.Enabled = running;
        _refreshModels.Enabled = !running;
        _model.Enabled = !running;
        _ollamaUrl.Enabled = !running;
        _maxReplies.Enabled = !running;
        _url.Enabled = !running;
        _go.Enabled = !running;
    }
}
