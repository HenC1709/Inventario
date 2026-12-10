# Plan de refactorización, desduplicación y auditoría Anti-Slop post-estabilización

Este documento registra los archivos que superan las 1.000 líneas en StockFlow, el mapa de separación por dependencias para eliminar código duplicado y el protocolo de auditoría Anti-Slop que ejecutaremos **únicamente después de cerrar los hallazgos pendientes de `AUDIT_REPORT.md` (`AUD-018` a `AUD-038`)** con la suite de pruebas estable.

## Condición de inicio

No ejecutar ninguna división de archivos ni limpieza visual de este documento mientras queden puntos abiertos en `AUDIT_REPORT.md`. El orden acordado es:

1. Completar `AUD-018` hasta `AUD-038` manteniendo compilación sin advertencias y 100 % de pruebas en verde.
2. Congelar cambios funcionales y crear un punto de control en Git antes de tocar archivos grandes.
3. Ejecutar la auditoría Anti-Slop en modo `after` sobre la interfaz ya estable.
4. Dividir los archivos de más de 1.000 líneas por tajadas verticales verificables, corriendo `dotnet test` tras cada extracción.

---

## Inventario medido de archivos que superan las 1.000 líneas

Medición exacta sobre el árbol de trabajo actual (11 archivos por encima del umbral):

| # | Archivo | Líneas | Responsabilidades mezcladas actualmente | Destino de separación |
|---|---------|-------:|-----------------------------------------|-----------------------|
| 1 | `src/TiendaBodegas.UI/Views/AuditView.xaml` | 2.857 | 14 estilos locales, barra de KPIs, barra de filtros y chips, tabla principal de eventos, menú de exportación y panel lateral de detalle con tabla de diferencias | `Views/Audit/AuditKpiHeaderControl.xaml`, `AuditFilterBarControl.xaml`, `AuditEventsGridControl.xaml`, `AuditDetailDrawerControl.xaml` + estilos a `Themes/Controls/` |
| 2 | `src/TiendaBodegas.UI/Views/LoginWindow.xaml` | 1.753 | 14 estilos locales, barra de ventana personalizada, panel izquierdo de marca y 4 vistas en línea: configuración inicial, inicio de sesión, recuperación por llave y revelado de llave | `Views/Auth/LoginBrandPanelControl.xaml`, `InitialSetupFormControl.xaml`, `SignInFormControl.xaml`, `PasswordRecoveryFormControl.xaml`, `RecoveryKeyRevealControl.xaml` |
| 3 | `src/TiendaBodegas.UI/Views/InventoryView.xaml` | 1.571 | 13 estilos locales, franja de métricas, barra de búsqueda/filtros desplegables, menús de herramientas/exportación y `DataGrid` principal con acciones por fila | `Views/Inventory/InventoryMetricsStripControl.xaml`, `InventoryToolbarControl.xaml`, `InventoryCatalogGridControl.xaml` + estilos compartidos |
| 4 | `src/TiendaBodegas.UI/Themes/Controls.xaml` | 1.375 | Diccionario monolítico con tipografía, tarjetas, botones, campos de texto, `ComboBox`, `DataGrid`, modales, `ScrollBar` e insignias | `Themes/Controls/Typography.xaml`, `Buttons.xaml`, `Inputs.xaml`, `CardsAndBadges.xaml`, `DataGrid.xaml`, `ModalsAndDrawers.xaml`, `MenusAndPills.xaml` agregados desde `Controls.xaml` |
| 5 | `src/TiendaBodegas.UI/Views/StoreCreditsView.xaml` | 1.358 | Estilo local de píldoras, 5 tarjetas de resumen, buscador con filtros, listado maestro de cuentas y panel derecho de cuotas, abonos, saldo a favor, reversas y bitácora | `Views/StoreCredits/CreditsSummaryStripControl.xaml`, `CreditsAccountListControl.xaml`, `CreditAccountDetailPaneControl.xaml` |
| 6 | `src/TiendaBodegas.UI/ViewModels/AuditViewModel.cs` | 1.301 | Filtros con *debounce*, chips activos, métricas de resumen, proyección de diferencias para el panel lateral, exportación CSV/Excel/PDF/paquete JSON e impresión de comprobantes | `ViewModels/Audit/AuditFilterStateViewModel.cs`, `AuditDetailDrawerViewModel.cs` y servicio `IFileExportDialogCoordinator` |
| 7 | `src/TiendaBodegas.UI/Views/DispatchesView.xaml` | 1.300 | 8 estilos locales, pestañas KPI, filtros, tabla de despachos y panel lateral de aprobación, paradas, devoluciones y evidencias | `Views/Dispatches/DispatchKpiTabsControl.xaml`, `DispatchesGridControl.xaml`, `DispatchDetailSidePanelControl.xaml` + estilos compartidos |
| 8 | `src/TiendaBodegas.UI/ViewModels/InventoryViewModel.cs` | 1.274 | Filtrado, ordenamiento, paginación, ajuste rápido por pasos (`+/-`), apertura de modales CRUD/QR/código de barras y exportaciones CSV/Excel/PDF | `ViewModels/Inventory/InventoryCatalogFilterViewModel.cs` y coordinación de exportación en `IFileExportDialogCoordinator` |
| 9 | `src/TiendaBodegas.UI/Services/WpfPrinterService.cs` | 1.131 | 5 constructores de `FlowDocument` térmicos, primitivas visuales de 80 mm, rasterizador PNG a 240 DPI y despacho a vista previa o impresora | `Services/Printing/ThermalDocumentPrimitives.cs`, `MovementTicketDocumentBuilder.cs`, `DispatchTicketDocumentBuilder.cs`, `SettlementTicketDocumentBuilder.cs`, `LabelTicketDocumentBuilder.cs`, `FlowDocumentPngRasterizer.cs` |
| 10 | `src/TiendaBodegas.UI/MainWindow.xaml` | 1.118 | 5 estilos locales, barra superior, barra lateral coloreada con geometrías SVG en línea, contenedor de vistas y capa de notificaciones *toast* | `Views/Shell/MainTopBarControl.xaml`, `MainSidebarControl.xaml`, `ToastOverlayControl.xaml` y diccionario `Themes/Icons/NavigationGeometries.xaml` |
| 11 | `src/TiendaBodegas.UI/ViewModels/ReportsViewModel.cs` | 1.085 | 4 reportes distintos (valorización, baja rotación, modificaciones y auditoría por empleado) junto con más de 12 comandos de exportación CSV/Excel/PDF/JSON | Sub-ViewModels por pestaña (`ValuationReportSectionViewModel`, `LowRotationReportSectionViewModel`, `ProductChangesReportSectionViewModel`, `EmployeeActivityReportSectionViewModel`) + `IFileExportDialogCoordinator` |

### Archivos en zona de vigilancia (865 a 999 líneas)

 Aún no cruzan las 1.000 líneas, pero conviene revisarlos en la misma pasada para evitar que superen el límite al crecer:

| Archivo | Líneas | Acción preventiva |
|---------|-------:|-------------------|
| `tests/TiendaBodegas.Tests/AuthAndThemeTests.cs` | 999 | Separar pruebas de autenticación (`AuthLifecycleTests.cs`) de las pruebas de tema y recursos (`ThemeSwitchingTests.cs`) |
| `src/TiendaBodegas.UI/ViewModels/StoreCreditsViewModel.cs` | 991 | Extraer el panel de detalle de cuenta y liquidaciones a `StoreCreditDetailViewModel.cs` |
| `src/TiendaBodegas.UI/ViewModels/BarcodeLabelViewModel.cs` | 879 | Extraer el armador de combos de mercado a `MarketComboBuilderViewModel.cs` o servicio de dominio ligero |
| `src/TiendaBodegas.UI/Views/DispatchTicketWindow.xaml` | 871 | Reutilizar estilos de campo modal desde `Themes/Controls/ModalsAndDrawers.xaml` |
| `src/TiendaBodegas.Application/Services/StoreCreditManager.cs` | 865 | Separar consultas/reportes de cartera respecto de comandos transaccionales de liquidación y reversa |

---

## Separación por dependencias y fronteras de módulos

### 1. Fragmentación segura de `Themes/Controls.xaml`
Mantener `src/TiendaBodegas.UI/Themes/Controls.xaml` como punto único de entrada (`MergedDictionaries`) para no romper ningún `pack://application:,,,/TiendaBodegas.UI;component/Themes/Controls.xaml` existente en `App.xaml` ni en las pruebas, moviendo las definiciones internas a diccionarios cohesivos:

- `Themes/Controls/Typography.xaml`: jerarquía de títulos, subtítulos, etiquetas de campo y texto monoespaciado tabular.
- `Themes/Controls/Buttons.xaml`: botones primarios, secundarios, suaves de peligro/éxito, botones de ícono e interruptores de pasos (`+/-`).
- `Themes/Controls/Inputs.xaml`: `ModernTextBoxStyle`, `PasswordBox`, buscadores y selectores de fecha.
- `Themes/Controls/MenusAndPills.xaml`: píldoras de filtro segmentadas, chips de preajuste y menús desplegables de exportación.
- `Themes/Controls/CardsAndBadges.xaml`: tarjetas de superficie, tarjetas KPI e insignias semánticas de estado.
- `Themes/Controls/DataGrid.xaml`: encabezados ordenables, filas, celdas compactas y celdas numéricas alineadas.
- `Themes/Controls/ModalsAndDrawers.xaml`: cromo de ventanas modales, micro-etiquetas de formulario y paneles laterales de detalle.

### 2. Desacoplamiento del motor de impresión térmica 80 mm
`WpfPrinterService` conservará únicamente la implementación de `IPrinterService` (abrir `ThermalTicketPreviewWindow` o enviar a `PrintDialog`), delegando la construcción y rasterización a clases sin estado:

- `ITicketDocumentBuilder<TDto>` o constructores directos internos bajo `Services/Printing/` para movimiento de stock, guía de despacho, liquidación de crédito y etiquetas QR/código de barras.
- `FlowDocumentPngRasterizer`: paginación fuera de pantalla a 240 DPI y recorte de área impresa para exportación PDF continua de 80 mm.

### 3. Coordinador único de guardado y exportación en capa UI
Extraer la secuencia repetida de `IDialogService.ShowSaveFileDialog` + escritura UTF-8 con o sin BOM / bytes binarios + captura de `IOException` y `UnauthorizedAccessException` + notificación de estado a un servicio `FileExportDialogCoordinator` inyectado en `InventoryViewModel`, `ReportsViewModel`, `AuditViewModel` y `BarcodeLabelViewModel`.

---

## Mapa de duplicados detectados para eliminar

### Duplicados en XAML (alrededor de 70 `<Style x:Key=...>` locales repartidos en vistas)

| Patrón duplicado | Archivos donde se repite | Unificación prevista |
|------------------|--------------------------|----------------------|
| Píldoras de filtro y pestañas segmentadas | `StoreCreditsView.xaml` (`CreditFilterPillButtonStyle`), `AuditView.xaml` (`AuditTabButtonStyle`, `AuditPresetChipStyle`), `BarcodeLabelWindow.xaml` (`SymbologyOptionButtonStyle`), `ReportsView.xaml` (`PrimarySegmentItemStyle`, `SubSegmentItemStyle`), `StockAdjustmentWindow.xaml` (`PresetChipButtonStyle`), `LoginWindow.xaml` (`CurrencyPillButtonStyle`) | `SegmentedPillToggleStyle` y `FilterChipButtonStyle` en `Themes/Controls/MenusAndPills.xaml` |
| Encabezados, filas y celdas de `DataGrid` | `AuditView.xaml` (7 estilos `AuditDataGrid*`), `InventoryView.xaml` (`InventoryColumnHeaderStyle`, `InventoryDataGridCellStyle`, `InventoryCenteredCellStyle`), `DispatchesView.xaml` (`DispatchDataGridRowStyle`), `SuppliersView.xaml` | Estilos base extendidos con `BasedOn` desde `Themes/Controls/DataGrid.xaml` |
| Micro-etiquetas de formularios modales y paneles laterales | `DispatchTicketWindow.xaml` (`ModalFieldLabelStyle`), `StockAdjustmentWindow.xaml` (`ModalFieldLabelStyle`), `DispatchesView.xaml` (`DetailMicroLabelStyle`), `AuditView.xaml` (`DrawerFieldLabelStyle`), `LoginWindow.xaml` (`AccessibleFieldLabelStyle`) | `FormFieldMicroLabelStyle` en `Themes/Controls/Typography.xaml` |
| Botones compactos de incremento/decremento y preajustes | `InventoryView.xaml` (`StockStepperButtonStyle`), `BarcodeScannerWindow.xaml` (`QtyStepperButtonStyle`), `BarcodeLabelWindow.xaml` (`CopyPresetButtonStyle`) | `CompactStepperButtonStyle` en `Themes/Controls/Buttons.xaml` |
| Menús desplegables de acciones y exportación | `AuditView.xaml` (`AuditExportToggleStyle`, `AuditExportMenuItemStyle`), `InventoryView.xaml` (`InventoryDropdownMenu*`, `InventoryToolbarMenuButtonStyle`) | `ToolbarDropdownToggleStyle` y `DropdownActionMenuItemStyle` en `Themes/Controls/MenusAndPills.xaml` |
| Botones de cierre de barra de título en ventanas sin borde | `LoginWindow.xaml`, `ThermalTicketPreviewWindow.xaml`, `ManualStoreCreditWindow.xaml`, `BarcodeLabelWindow.xaml`, `DispatchTicketWindow.xaml`, `StockAdjustmentWindow.xaml` | `ModalHeaderCloseButtonStyle` en `Themes/Controls/ModalsAndDrawers.xaml` |

### Duplicados en C# (ViewModels y pruebas)

1. Estado de mensajes en pantalla (`StatusMessage`, `IsErrorMessage`, `SetSuccessStatus`, `SetErrorStatus`, `ClearStatus`) repetido en `SettingsViewModel`, `StoreCreditsViewModel`, `BarcodeLabelViewModel`, `DispatchesViewModel`, `InventoryViewModel`, `ReportsViewModel`, `AuditViewModel` y `UserManagementViewModel`: extraer clase base ligera `StatusViewModelBase : ObservableObject` (o componente `StatusBannerState`) sin romper enlaces XAML existentes.
2. Bloques `ShowSaveFileDialog` + `File.WriteAllBytes` / `File.WriteAllText` + manejo de errores de E/S repetidos en 4 ViewModels y 1 ventana: centralizar en `FileExportDialogCoordinator`.
3. Auxiliares de pruebas `RunOnSta` / `RunOnStaThread` y dobles de prueba vacíos de `IDialogService` repetidos en más de 10 archivos de `tests/TiendaBodegas.Tests/`: mover una implementación configurable `ConfigurableTestDialogService` y `StaTestRunner.Run(...)` a `tests/TiendaBodegas.Tests/TestInfrastructure.cs`.

---

## Protocolo de la auditoría Anti-Slop + Ponytail (post-`AUDIT_REPORT.md`)

Una vez cerrado `AUD-038` y confirmado que toda la batería de pruebas pasa:

### Fase 1: Auditoría Anti-Slop en modo `after` (solo lectura primero)
Cargar los cinco módulos locales instalados en `.agents/skills/`:
- `.agents/skills/antislop/SKILL.md` (filtro principal, puertas duras R-02, R-03, R-17, R-24..R-27, R-32..R-39 y puertas de propósito)
- `.agents/skills/antislop-copywriting/SKILL.md` (textos en español natural, cero rayas largas, microcopia específica de acción, sin frases de relleno)
- `.agents/skills/antislop-human/SKILL.md` (contraste WCAG AA en tema claro y oscuro, foco de teclado visible, cierre con `Escape`, objetivos táctiles/clicables mínimos, respeto a `ReducedMotion`)
- `.agents/skills/antislop-layoutmobile/SKILL.md` (reflujo en ventanas redimensionadas, recortes de texto, desbordamientos horizontales en rejillas y paneles laterales)
- `.agents/skills/antislop-code/SKILL.md` (higiene de comentarios: eliminar comentarios redundantes generados por IA conservando los que explican invariantes reales de negocio, concurrencia o SQLite)

Entregable de la Fase 1:
- Generar `anti-slop/audit-001-YYYY-MM-DD.md` con hallazgos numerados correlativamente, regla citada (`R-XX`), archivo/línea y prioridad (`HIGH` para Hard Gate, `MEDIUM` para Purpose-Gate, `LOW` para Quality Locks).
- Esperar selección explícita de números por parte del usuario antes de aplicar correcciones visuales o de textos.

### Fase 2: Ejecución del desglose modular con control `ponytail`
Para cada uno de los 11 archivos mayores de 1.000 líneas, en orden descendente de tamaño:
1. Unificar primero los estilos compartidos en `Themes/Controls/*` para reducir líneas reales antes de crear `UserControl` nuevos.
2. Extraer únicamente subcomponentes con frontera clara de datos (evitar capas intermedias vacías o *wrappers* de reenvío puro, aplicando `.agents/skills/ponytail/SKILL.md` y `.agents/skills/ponytail-review/SKILL.md`).
3. Verificar que cada archivo resultante quede por debajo de ~600 líneas y que la suma total del repositorio tenga **reducción neta de líneas** gracias a la eliminación de estilos y utilidades duplicadas.
4. Ejecutar `dotnet build -m:1` y `dotnet test --no-build` al terminar cada archivo antes de pasar al siguiente.
5. Cerrar con una pasada de `.agents/skills/ponytail-audit/SKILL.md` para detectar código muerto o ayudantes huérfanos tras la separación.
