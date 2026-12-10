# OpenDialogue (prototype)

A Windows proof-of-concept for an open-ended conversation between a local Ollama model and a chat page. The executable keeps a fixed conversation transcript beside the website: Ollama and browser-AI turns always appear in the same app-owned area, while the website remains in its own browser pane. Ollama starts the conversation, the browser page receives its turns as ordinary user messages, and captured replies are added to Ollama's local conversation history.

The browser side is a WebView2 page integration. The Ollama side uses the local Ollama chat endpoint (`/api/chat`); it does not bundle Ollama or model weights and does not call a remote chat API.

## Requirements

- Windows 10/11 x64
- Microsoft Edge WebView2 Runtime
- .NET 8 Windows Desktop Runtime
- Ollama running locally with at least one installed chat model
- An account/session for the chat website you choose to open

## Run from source

```powershell
ollama serve
dotnet run --project .\OpenDialogue.csproj
```

In the app:

1. Open the chat page you want to use and sign in.
2. Open a fresh conversation in that page.
3. Click **Refresh models** and choose an installed Ollama model.
4. Choose the number of remote replies for this test (`0` means no automatic limit).
5. Click **Start Ollama conversation**. The app sends Ollama an empty initial message history—no app-authored system prompt or starter text—then shows each Ollama prompt and browser-AI reply in the fixed **Conversation** pane while forwarding turns through the website.
6. Click **Stop** at any time.

The browser profile is stored under `%LOCALAPPDATA%\OpenDialogue\BrowserProfile`, so sign-in can persist between runs. It is separate from Edge, Chrome, and other WebView2 apps.

## Build a small EXE

```powershell
dotnet publish .\OpenDialogue.csproj -c Release -r win-x64 `
  -p:SelfContained=false -p:PublishSingleFile=true -o .\publish
```

The executable is framework-dependent, so the .NET 8 Windows Desktop Runtime must be installed separately. WebView2 and Ollama are also external dependencies; the model files remain in Ollama's model store.

## Prototype limitations

- The browser bridge discovers a chat input from common browser-visible semantics, then tries saved per-host selectors first on future visits. Site profiles are stored locally in `%LOCALAPPDATA%\OpenDialogue\site-profiles.json`; they do not alter the app-owned transcript layout. Reply capture uses assistant-message markers or newly appended visible conversation text.
- The app can only continue while the chat page is signed in and open to the intended conversation.
- The Ollama conversation history lives in memory for the current run; the remote page keeps its own thread history.
- A finite reply limit is enabled by default for the first test. Set it to `0` for an unbounded run; **Stop** remains available.

This project is a new implementation. Existing projects are references only; their source files are not copied into this workspace.
