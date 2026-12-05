<!-- novolis-pkg-brand:start -->
[![Novolis](https://raw.githubusercontent.com/Novolis-Platform/.github/main/brand/logo-icon.png)](https://novolis-platform.github.io/.github/novolis-avalonia/)

[Novolis](https://github.com/Novolis-Platform) · [Docs](https://novolis-platform.github.io/.github/novolis-avalonia/) · [Source](https://github.com/Novolis-Platform/novolis-avalonia)
<!-- novolis-pkg-brand:end -->

# Novolis.Avalonia.Work

Avalonia work board and commit choice bound to [`Novolis.Work.Abstractions`](https://github.com/Novolis-Platform/novolis-workspaces). The host supplies the issue store, sign-in, and push. This library does not call GitHub.

## Install

```bash
dotnet add package Novolis.Avalonia.Work
```

## Quick start

The host owns the issue store and sign-in. Show a snapshot on the board:

```csharp
var board = new WorkBoard();
board.Show(new WorkBoardState
{
    Tracker = tracker,
    Authenticated = true,
    Issues = issues,
});
```

## Controls

| Control | Role |
|---------|------|
| `WorkBoard` | Sign in, start a work item, pick an open item, stop linking |
| `WorkCommitBar` | Choose whether the next commit closes the active item |
| `WorkBoardState` | Snapshot the host passes into `WorkBoard.Show` |
