<!-- novolis-pkg-brand:start -->
[![Novolis](https://raw.githubusercontent.com/Novolis-Platform/.github/main/brand/logo-icon.png)](https://novolis-platform.github.io/.github/novolis-avalonia/)

[Novolis](https://github.com/Novolis-Platform) · [Docs](https://novolis-platform.github.io/.github/novolis-avalonia/) · [Source](https://github.com/Novolis-Platform/novolis-avalonia)
<!-- novolis-pkg-brand:end -->

# Novolis.Avalonia.Render

Shared studio renderer for CAD Studio and 4D Studio: quality settings, Picture Viewer, and the host contract that each app implements.

## Install

```bash
dotnet add package Novolis.Avalonia.Render
```

## Quick start

The host supplies the camera, engines, and output folder. The shared session opens settings and the Picture Viewer:

```csharp
var session = new StudioRenderSession(host, StudioRenderIds.Cad);
await session.OpenSettingsAsync();
await session.RenderToPictureViewerAsync();
```

## Controls

| Type | Role |
|------|------|
| `StudioRenderSettings` | Engine, preset, size, format, camera, antialiasing, alpha, AO, ambient, auto-save, frame range |
| `StudioRenderSettingsDialog` | Cinema 4D-style render settings editor |
| `StudioPictureViewerWindow` | Zoomable still viewer with history and save |
| `IStudioRenderHost` | App callbacks for camera, stills, and status |
