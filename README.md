# MoneyOverlay V2

Overlay HUD financiero y cripto moderno para **Windows 11**, reconstruido desde cero sobre **.NET 10**, **WPF (XAML + MVVM)**, **Binance WebSockets**, soporte **multi-monitor real** e instalador con auto-actualizaciones mediante **Velopack**.

---

## Mejoras de V2 frente a V1 (`Pepe-Overlay`)

| Área | V1 (`Pepe-Overlay`) | V2 (`MoneyOverlay-V2`) |
| --- | --- | --- |
| **Plataforma y UI** | Interfaz legacy acoplada | **.NET 10 + WPF XAML (MVVM)** con `CommunityToolkit.Mvvm`, **sin WinForms ni `System.Drawing`** |
| **Estética** | Panel rígido básico | **Fluent glassmorphism** (5 temas: Obsidian, Oled, Cyber, Emerald, Ghost), esquinas redondeadas DWM y **números tabulares** (`Tabular`) sin saltos horizontales |
| **Modo de pantalla** | Lista fija invasiva | **Dynamic Pill (Isla compacta)** de ~34 px que rota/fija activos y se expande al acercar el cursor incluso en modo click-through |
| **Datos en vivo** | Sondeo REST repetitivo | **Binance WebSockets** combinado (`wss://stream.binance.com:9443`) + reconexión con backoff exponencial (`2s → 4s → 8s → 30s`), Yahoo Finance paralelo (`SemaphoreSlim(4)`), fallback FX y CoinGecko |
| **Activos** | Lista fija en código | **Catálogo extensible** (BTC, PEPE, ETH, SOL, NDX, NQ, SPX, MXN, GOLD) + creación/eliminación de tickers personalizados Binance o Yahoo |
| **Alarmas y Radar** | Alertas limitadas | Motor puro `AlertEngine` con **alarmas de precio Below/Above**, **shorthand de dígitos para PEPE** (p. ej. `427`), y **Radar de Volatilidad multi-temporalidad** (`15m / 1h / 4h / 24h`) con cooldowns |
| **Audio** | Bug de liberación en vista previa | `AlarmAudioService` PCM 44.1 kHz 16-bit en memoria (`WakeUpSiren`, `FastPulse`, `SoftBeep`) con volumen por software y ciclo de vida seguro |
| **Multi-monitor** | Problemas con coordenadas negativas | `MonitorHelper` con `EnumDisplayMonitors`, soporte para **X/Y negativos**, DPI dinámico (`TransformFromDevice`) y cuadrícula de **9 anclajes** |
| **Persistencia y Logs** | Guardado directo frágil | `AtomicConfigStore` (`.tmp → File.Replace` con respaldo `.bak` y recuperación automática) + `FileLogger` rotativo |
| **Instancia y Tray** | Gestión básica | Instancia única (`Mutex` + `EventWaitHandle` con cancelación limpia), bandeja WPF (`H.NotifyIcon.Wpf`) |
| **Instalación y Updates** | Reemplazo manual | **Velopack** (`Setup.exe` + auto-actualizaciones desde GitHub Releases y detección de modo portátil/desarrollo) |

---

## Arquitectura

La solución `MoneyOverlay.sln` está dividida en 3 proyectos con separación estricta entre lógica de dominio y UI:

```text
MoneyOverlay-V2/
├── src/
│   ├── MoneyOverlay.Core/        # net10.0 — dominio puro sin dependencias de UI
│   │   ├── Alerts/               # PriceAlarm, AlertSignal, RadarMetrics, AlertEngine
│   │   ├── Assets/               # AssetDefinition, AssetCatalog, AssetQuote, PriceFormatter
│   │   ├── Config/               # OverlayConfig (SchemaVersion 2), AtomicConfigStore
│   │   ├── Logging/              # IAppLogger, FileLogger (rotación 2 MB), NullLogger
│   │   └── MarketData/           # OhlcCandle, CandleHistoryStore, Binance/Yahoo clients, Orchestrator
│   └── MoneyOverlay.App/         # net10.0-windows — WPF MVVM + Interop Win32
│       ├── Audio/                # AlarmAudioService (síntesis WAV PCM en memoria)
│       ├── Interop/              # Win32OverlayInterop, MonitorHelper, GlobalHotkeyManager, StartupRegistryService
│       ├── Services/             # AppController, AppUpdateService (Velopack)
│       ├── Themes/               # BaseStyles.xaml + 5 temas + ThemeManager
│       ├── Tray/                 # TrayIconService (H.NotifyIcon.Wpf)
│       ├── ViewModels/           # AssetTileViewModel, OverlayViewModel, DashboardViewModel
│       └── Views/                # OverlayWindow, DashboardWindow, AlarmPopupWindow
├── tests/
│   └── MoneyOverlay.Core.Tests/  # Pruebas unitarias xUnit (formatters, config, velas, alertas)
├── scripts/
│   └── pack-release.ps1          # Test + publish self-contained + empaquetado Velopack
└── .github/workflows/
    ├── ci.yml                    # Compilación y pruebas automáticas en push/PR
    └── release.yml               # Release automático en tags v* o workflow_dispatch
```

---

## Características clave

### Dynamic Pill (Isla compacta)
- Es el modo predeterminado (`OverlayLayoutMode.DynamicPill`): una cápsula minimalista de ~34 px con indicador WebSocket en vivo, 1–2 activos fijados o en rotación automática, precio tabular y badge porcentual compacto.
- Se expande suavemente al acercar o pasar el cursor **incluso cuando el overlay tiene click-through (`WS_EX_TRANSPARENT`)**, leyendo coordenadas reales con Win32 `GetCursorPos` + `TransformFromDevice` y un *debounce* de colapso de 350 ms.
- El timer de proximidad (75 ms) se activa **únicamente** cuando es necesario (`DynamicPill + PillExpandOnHover`, `AutoFadeOnMouseHover` o `AutoPeekOnEdgeHover`) y se detiene automáticamente en reposo.
- También dispone de modos **Grid**, **Vertical**, **Horizontal**, **MinimalistMode** y **SleepMode** gigante centrado.

### Fluent Glassmorphism y números tabulares
- 5 temas dinámicos congelados (`Obsidian`, `Oled`, `Cyber`, `Emerald`, `Ghost`) con superficies translúcidas oscuras, borde especular sutil de 1 px y badges semánticos verde/rojo.
- El Dashboard aplica DWM Dark Mode, esquinas redondeadas y fondo Mica nativo de Windows 11.
- Todos los estilos de precios, porcentajes, cápsulas y métricas de radar usan `Typography.NumeralAlignment="Tabular"` para evitar saltos horizontales al actualizar ticks en vivo.

### Binance WebSockets y motor de mercado
- Conexión combinada en tiempo real a `wss://stream.binance.com:9443/stream?streams=...` (`<symbol>@ticker`) con reconexión automática (`2s → 4s → 8s → 30s`).
- Reinicio automático del stream si cambia el conjunto activo de activos Binance.
- **Yahoo Finance** en paralelo con límite de concurrencia (`SemaphoreSlim(4)`) y símbolos de respaldo (`QQQ` para NDX, `SPY` para SPX).
- Tipo de cambio **USD/MXN** con fallback en `open.er-api.com/v6/latest/USD`, y **GOLD (`GC=F`)** con fallback en `PAXGUSDT`.
- Respaldo batch de **CoinGecko** y REST de Binance si el WebSocket se desconecta.
- Historial intradía de velas de 15 minutos (`CandleHistoryStore`) con retención de 25 h que preserva ticks en vivo posteriores al cierre de la última vela.

### Soporte multi-monitor y anti-estorbo
- Enumeración real de monitores con `EnumDisplayMonitors`, soporte completo para **coordenadas negativas** en pantallas secundarias y escalado por monitor DPI.
- Cuadrícula interactiva de **9 anclajes** (`TopLeft` … `BottomRight`) más modo libre de arrastre y escala con rueda del ratón cuando está desbloqueado.
- **Hover-fade** (atenuación configurable al pasar el mouse) y **edge-peek** para que el HUD nunca estorbe.

---

## Atajos de teclado globales

| Atajo | Acción |
| --- | --- |
| `Ctrl+Alt+M` | Bloquear / Desbloquear movimiento y escala (drag & scroll) |
| `Ctrl+Alt+D` | Activar / Desactivar **Sleep Mode** (vista grande centrada) |
| `Ctrl+Alt+H` | Mostrar / Ocultar overlay *(configurable desde Sistema)* |
| `Ctrl+Alt+S` | Silenciar alarma activa |

> Si algún atajo entra en conflicto con otra aplicación, `GlobalHotkeyManager` registra el aviso y nunca falla silenciosamente.

---

## Compilación y pruebas

Requisitos:
- Windows 10/11
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)

```powershell
# Restaurar dependencias
dotnet restore MoneyOverlay.sln

# Compilar en modo Release
dotnet build MoneyOverlay.sln -c Release --no-restore

# Ejecutar pruebas unitarias
dotnet test MoneyOverlay.sln -c Release --no-build

# Ejecutar la aplicación
dotnet run --project src/MoneyOverlay.App/MoneyOverlay.App.csproj -c Release
```

Configuración y logs locales:
- Configuración: `%APPDATA%\MoneyOverlay\config.json` (respaldo automático en `.bak`; si existe `portable.mode` junto al ejecutable, se guarda en la carpeta local).
- Logs: `%LOCALAPPDATA%\MoneyOverlay\logs\app.log` (rotación automática a 2 MB, 2 respaldos).

---

## Instalador Velopack y flujo de releases

La empaquetación genera un instalador self-contained (`win-x64`) con **Velopack**:

1. Instala la CLI de Velopack una sola vez:
   ```powershell
   dotnet tool install -g vpk
   ```
2. Ejecuta el script de release:
   ```powershell
   .\scripts\pack-release.ps1 -Version 2.0.0 -Rid win-x64
   ```
   El script:
   - Ejecuta `dotnet test MoneyOverlay.sln -c Release`.
   - Publica `MoneyOverlay.App` en modo `self-contained` dentro de `publish/`.
   - Empaqueta con `vpk pack` generando `Releases\MoneyOverlay-win-Setup.exe`, `Releases\releases.win.json` y el paquete `.nupkg` de actualización delta.

### Releases automáticos en GitHub
El workflow `.github/workflows/release.yml` se ejecuta automáticamente al:
- Publicar un tag con formato `v*` (por ejemplo: `git tag v2.0.0 && git push origin v2.0.0`), o
- Lanzarlo manualmente desde la pestaña **Actions → Release** (`workflow_dispatch`) indicando la versión semántica.

Los artefactos de `Releases/*` se suben automáticamente al GitHub Release correspondiente y son consumidos por `AppUpdateService` (`Velopack.UpdateManager`) dentro de la aplicación instalada.
