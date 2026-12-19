# Veil

Veil is a free Windows screen annotation tool and a lightweight alternative to Epic Pen. Draw on top of slides, browsers, PDFs, and other desktop apps, then switch to Cursor to keep using the app underneath while your ink stays visible.

[Download Veil for Windows](https://github.com/devtanush/veil-on-screen-draw/releases/latest)

Run `Veil.exe` on Windows 11 x64. The download includes the .NET 8 Desktop Runtime. Look for the small pill near the bottom-right of your primary display.

![Drawing over a sample page and switching to Cursor](assets/draw-and-click.gif)

## Drawing

| Action | Control |
| --- | --- |
| Toggle drawing mode | **Ctrl+Shift+D**, or click the pill to enter |
| Exit drawing mode | **Esc** while drawing, or **Ctrl+Shift+D** from any tool |
| Pen | Select the pen. Click it again for color and stroke width. |
| Eraser | Sweep across a mark to remove the whole stroke or shape. |
| Lasso | Loop around whole marks, then press **Delete** or click the trash icon to remove them together. Press **Esc** to cancel the selection. |
| Shapes | Choose a shape from Basics, Triangles, Polygons, Circles, or Solids. Drag on the canvas to draw it. |
| Frosted backdrop | Click the last toolbar icon to show a heavily blurred view of that display behind your ink. Click again to hide it. Each activation samples a fresh backdrop. |
| Cursor | Switch to the pointer icon to click, scroll, and type in other apps while the ink stays visible. |
| Erase all | Click the trash icon. Use Undo to restore the cleared drawings. |
| Undo and redo | **Ctrl+Z** and **Ctrl+Shift+Z** while drawing, or right-click the toolbar grip from any tool |

Drag the six-dot grip to move the toolbar. Veil remembers its position between launches. Right-click the pill or the toolbar grip to change the shortcut, choose the pill's corner, or quit Veil.

Veil hides the ink when you leave drawing mode and restores it when you return. Drawings and undo history are kept for the current session. Settings are stored in `%LOCALAPPDATA%\Veil\settings.json`.

Shapes include triangles, regular polygons, circle diagrams, and solids. The Circles tab has angle presets for arcs, sectors, and circular segments.

![Drawing a right triangle, hexagon, and circular sector](assets/geometry.gif)

Veil draws on the Windows desktop where normal topmost windows are allowed. Windows may place protected surfaces, the secure desktop, and exclusive-fullscreen apps outside its reach. The floating controls and their menus use a frosted backdrop with a 30% black tint and adaptive icon contrast. The control material is sampled before it opens and refreshed when Windows can exclude the control from its own background capture.

Veil runs independently and also integrates with [Tahoe Bar](https://github.com/devtanush/tahoe-bar) when both applications are installed. Its drawing canvas leaves Tahoe Bar's reserved screen area accessible.

## Launch at Windows startup

Put `Veil.exe` somewhere you plan to keep it before opening it. Veil asks once whether it should start when you sign in to Windows. Choose **Yes** to add a Startup shortcut, or **No** to launch it manually.

To change your mind, press **Win+R**, enter `shell:startup`, and add or remove the **Veil** shortcut.

## Build from source

Use a .NET SDK that can target .NET 8 on Windows. Publish the self-contained x64 executable with:

```powershell
dotnet publish Veil.csproj -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=embedded -o dist/Release
```

## Run the desktop smoke test

Quit Veil before running the test. The test uses the keyboard and mouse on your interactive Windows desktop, opens a temporary form behind the canvas, and uses an isolated settings folder. It requires the .NET 10 SDK used by the test harness.

```powershell
dotnet run --project tests/Veil.Smoke.csproj -c Release -- dist/Release/Veil.exe
```
