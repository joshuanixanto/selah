# Selah

Selah is a minimal Windows floating music player built with WPF and C#.

The application keeps the top-anchored floating island interaction: a thin notch while idle, a compact live player while media is active, and an expanded music panel while the pointer is over the island.

## Current scope

This rebuild intentionally focuses on the music-player foundation only.

- Borderless, transparent, always-on-top floating window.
- Idle notch, compact mini-player, and expanded player states.
- Windows Global System Media Transport Controls (GSMTC) integration.
- Track title, artist, source application, and album artwork.
- Play/pause, previous, and next controls.
- Live playback timeline with click/drag seeking when the media app supports it.
- Dedicated lyrics area reserved for a future lyrics provider.

Lyrics are currently a placeholder. Windows Media Session does not provide a universal lyrics API, so lyrics need a separate provider/integration. System volume control is also not included in this first milestone.

## Requirements

- Windows 10/11 x64
- .NET 10 SDK
- Windows Desktop targeting pack for the target framework

## Run

```powershell
dotnet restore .\src\Selah\Selah.csproj
dotnet run --project .\src\Selah\Selah.csproj
```

## Structure

- `App.xaml`: shared OLED-black palette and visual tokens.
- `MainWindow.xaml`: floating island, compact player, expanded player, and lyrics layout.
- `MainWindow.xaml.cs`: window-state transitions, UI binding, timeline interpolation, and seek interaction.
- `Models/MediaSessionSnapshot.cs`: immutable snapshot of the active Windows media session.
- `Services/MediaPlayerService.cs`: Windows media-session discovery and playback commands.

## Design boundaries

The window handles presentation and pointer-driven floating behavior. `MediaPlayerService` owns Windows media-session access. `MediaSessionSnapshot` is the data contract between the service and UI.

Do not put Windows media API calls directly in XAML event handlers. Future integrations should remain separate services.
