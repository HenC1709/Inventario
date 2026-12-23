# Plan de Refactor Visual y Pivote a Proveedores — StockFlow (`TiendaBodegas`)

> **Estado (2026-11-24):** **100% completado** — MVP 4 (`R0`–`R10`), extensiones **`N1`–`N3`** (Tickets 80 mm, PDF QuestPDF, Excel ClosedXML) y **MVP 5 (`N4`–`N7`)** (SQLite, `%LOCALAPPDATA%\StockFlow`, backup/restore, Serilog, empaquetado `StockFlow.exe` e Inno Setup, capturas y versionado `docs/`) cerrados (`0` warnings/errores, `65/65` pruebas pasando).  
> **Base actual:** rama `main` en `cc10b11` (PR #4 `refactor/visual-wpf` mergeado sobre MVP 3 `2fdebeb`).  
> **Fuentes de referencia:** `referencia/referencia.md`, `referencia/referencia-ui.jsx` y capturas visuales de diseño (carpeta temporal `referencia/` retirada en `R10` tras completar la implementación).

---

## 1. Contexto y alcance real

Aunque `referencia/referencia.md` describe inicialmente un *refactor solo visual* sin cambios de modelo, incorporar el cambio solicitado de **Bodegas → Proveedores** (tal como aparece en las capturas) impacta directamente el dominio y la persistencia:

| Aspecto | Estado actual | Estado objetivo |
|---|---|---|
| Entidad principal de origen | `Warehouse` (múltiples bodegas, `bodegas.json`) | `Supplier` (directorio de proveedores, `proveedores.json`) |
| Alcance del almacén | Multi-bodega con stock por bodega | Almacén único con stock global y proveedor por producto |
| Movimientos | `Entry`, `Exit` y `Transfer` entre bodegas | `Entry` (reposición/compra) y `Exit` (venta/salida); se retiran traslados |
| Campos de `Product` | `Id`, `Name`, `SKU`, `Price`, `MinStock` | `Id`, `SKU`, `Name`, `Category`, `SupplierId`, `PurchasePrice`, `SalePrice`, `MinStock` |
| Navegación lateral | `Bodegas`, `Productos`, `Stock por Bodega`, `Movimientos` | `DASHBOARD`, `INVENTARIO`, `PROVEEDORES`, `VENTAS`, `REPORTES`, `AJUSTES` |

---

## 2. Sistema visual y tokens WPF objetivo

Todo el diseño se centralizará en diccionarios de recursos (`Themes/Colors.xaml` y `Themes/Controls.xaml`) cargados desde `App.xaml` antes de rediseñar las vistas.

### Paleta de colores

| Rol | Token / Referencia | Hex |
|---|---|---|
| Fondo principal de ventana | `pearl-100` (degradado `#FDFCFB` → `#F3EFEA`) | `#F9F7F4` |
| Fondo de sidebar | `sidebar-pearl` (`#FCFBF9` → `#F4F0EB`) | `#FCFBF9` / `#F4F0EB` |
| Tarjetas, tablas e inputs | Surface blanco | `#FFFFFF` |
| Bordes suaves / divisores | `pearl-300` / `pearl-200` | `#E5DFD7` / `#F2EEE9` |
| Texto principal / secundario | Stone 900 / 700 / 500 | `#1C1917` / `#44403C` / `#78716C` |
| Ítem activo sidebar y alerta KPI | `warm-100` (fondo) / `warm-200` (borde) | `#FDE8D8` / `#F9D1B3` |
| Indicador lateral activo (4 px) y acento | `warm-500` / `warm-600` / `warm-700` | `#C86D44` / `#A6522E` / `#843E20` |
| Botón primario frío y hover | `cool-600` / `cool-700` | `#1E4E79` / `#163B5C` |
| Botón secundario frío | `cool-50` (borde `cool-200`, texto `cool-700`) | `#EFF5FA` / `#BDD3E8` / `#163B5C` |
| Botones icono de acciones en tabla | `cool-100` | `#DCE8F3` |
| Badge `En Stock` / `Activo` | Verde esmeralda | Fondo `#D1FAE5` · Texto `#065F46` |
| Badge `Bajo Stock` / `En revisión` | Cálido durazno (`warm-100`) | Fondo `#FDE8D8` · Borde `#F9D1B3` · Texto `#843E20` |
| Badge `Sin Stock` | Rojo suave | Fondo `#FEE2E2` · Texto `#B91C1C` |

### Componentes clave de layout
1. **Sidebar izquierdo:** ancho fijo limpio, texto en mayúsculas, indicador vertical terracota (`4px`) en la vista activa, badge numérico en `INVENTARIO` y bloque de usuario `Admin / Usuario` al pie.
2. **Tarjetas KPI superiores:** 4 tarjetas con `CornerRadius="16"` (primera con borde terracota de foco y segunda con fondo durazno suave para alertas).
3. **Barra de herramientas:** buscador a la izquierda, `ComboBox` de filtros (`Categoría`, `Estado`, `Proveedor`) y botones de acción fríos alineados a la derecha.
4. **Tabla de datos:** encabezados limpios ordenables, píldoras semánticas de estado, botones icono compactos (`Editar` / `Eliminar`) por fila y pie de tabla con contador y paginación.

---

## 3. Plan de tareas por prioridad

### AHORA — Refactor visual + pivote Bodegas → Proveedores

- [x] **R0. Resguardo previo en Git**
  - Confirmado: commit `2fdebeb` (MVP 3, `0` warnings/errores y `31/31` pruebas pasando) resguardado en `main` y como base de la rama `refactor/visual-wpf`.
  - Confirmado: `referencia/` ya figura en `.gitignore` (regla verificada); queda únicamente el cambio local `docs/` → `docs` en `.gitignore` pendiente de decisión del usuario.

- [x] **R1. Sistema de tokens y tema global WPF (`Themes/`)**
  - Crear `src/TiendaBodegas.UI/Themes/Colors.xaml` con toda la paleta perlada, cálida, fría y semántica.
  - Crear `src/TiendaBodegas.UI/Themes/Controls.xaml` con estilos reutilizables: tarjetas KPI, botones primarios/secundarios/icono, `TextBox`, `ComboBox`, `DatePicker`, píldoras de estado, `DataGrid` y ventanas modales.
  - Cargar ambos diccionarios en `src/TiendaBodegas.UI/App.xaml`.

- [x] **R2. Cambio de dominio Bodegas → Proveedores (`Domain` + `Application` + `Infrastructure` + `Tests`)**
  - Reemplazar `Warehouse` / `IWarehouseRepository` / `WarehouseRepository` (`bodegas.json`) por `Supplier` (`Id`, `Code`, `Name`, `Contact`, `MainCategory`, `Status` — enum `SupplierStatus`) + `ISupplierRepository` + `SupplierRepository` (`proveedores.json`).
  - Ampliar `Product` con `Category`, `SupplierId`, `PurchasePrice` y `SalePrice`, manteniendo `MinStock` y compatibilidad de deserialización con `productos.json` existentes.
  - Simplificar `StockMovement`, `IInventoryService` e `InventoryManager` a un almacén único (`Entry` y `Exit`), retirando traslados multi-bodega y conservando mensajes de validación en español.
  - Actualizar `ICatalogService`, `CatalogManager`, `JsonDataContext`, datos semilla en `DependencyInjection.cs` y toda la suite xUnit hasta lograr compilación sin warnings y pruebas en verde.

- [x] **R3. Shell principal y Sidebar (`MainWindow` + `MainViewModel`)**
  - Aplicar fondo perlado y estructura de sidebar + área principal en `MainWindow.xaml`.
  - Configurar `MainViewModel` para navegar entre las 6 secciones (`DASHBOARD`, `INVENTARIO`, `PROVEEDORES`, `VENTAS`, `REPORTES`, `AJUSTES`), exponiendo el contador dinámico para el badge de `INVENTARIO` y bloque inferior `Admin / Usuario`.

- [x] **R4. Vista `INVENTARIO` (unifica Productos + Stock)**
  - Cabecera `Inventario de Productos` con subtítulo e indicador `"Sincronizado localmente"`.
  - 4 tarjetas KPI clicables (`Total Productos` para limpiar filtros, `Bajo Stock / Agotados` para filtrar alertas, `Categorías Activas` y `Valor Estimado` en la moneda configurada).
  - Barra de herramientas con buscador en tiempo real, filtros por `Categoría`, `Estado` (`En Stock`, `Bajo Stock`, `Sin Stock`) y `Proveedor`, más botones `+ Agregar Producto` y `Exportar CSV`.
  - Tabla ordenable y paginada con columnas (`SKU`, `Producto`, `Categoría`, `Precio Compra`, `Precio Venta`, `Stock`, `Estado`, `Acciones`), encabezados dinámicos según moneda activa (`PRECIO COMPRA (COP/USD/EUR)` / `PRECIO VENTA (COP/USD/EUR)`), formato `CurrencyAmountConverter` (p. ej. `` `COP $24,500` ``) y botones icono por fila en azul `#DCE8F3`.
  - Rediseño del modal `ProductFormWindow.xaml` (2 columnas SKU/Categoría, Nombre, Proveedor, 3 columnas Precio Compra / Precio Venta / Stock + Stock Mínimo con parseo de separadores de miles colombianos en `COP`) y diálogo de confirmación estilizado.

- [x] **R5. Vista `PROVEEDORES` (CRUD completo)**
  - Sustituir `WarehousesView` / `WarehousesViewModel` por `SuppliersView` / `SuppliersViewModel`.
  - Tabla con `ID` (`PRV-01`), `Razón Social`, `Contacto`, `Categoría Principal`, `Estado` (`Activo` / `En revisión`) y acciones de edición/eliminación.
  - Modal `SupplierFormWindow` con `INotifyDataErrorInfo` y bloqueo de eliminación si existen productos vinculados al proveedor.

- [x] **R6. Vista `VENTAS` (Movimientos: Salidas/Ventas y Entradas)**
  - Rediseñar `MovementsView` / `MovementsViewModel` y `MovementFormWindow` al estilo de la captura (`Registro de Ventas y Salidas`), listando tarjetas/filas limpias con fecha, unidades, producto y monto total, manteniendo filtros por fecha/tipo y registro validado de `Salida / Venta` y `Entrada`.

---

### NECESARIO — Pantallas complementarias y camino a release

- [x] **R7. Vista `DASHBOARD`**
  - Panel `Distribución de Stock por Categoría` con barras de progreso horizontales en terracota (`TerracottaProgressBarStyle`) y acceso directo `Ir al inventario →`.
  - Panel `Alertas de Reposición` en tono cálido `warm-50` con productos críticos y botón `Revisar productos críticos` que navega al inventario filtrado.

- [x] **R8. Vista `REPORTES` y exportaciones**
  - Pantalla de reportes con tarjetas de acción (`Valoración de Inventario` con descarga CSV real y `Productos con Rotación Baja` sin movimientos en los últimos 30 días + vista previa y descarga CSV).
  - Pendiente para fase posterior: generación/impresión de tickets `FlowDocument` 80 mm (**N1**), exportación PDF con QuestPDF (**N2**) y reportes Excel con ClosedXML (**N3**).

- [x] **R9. Vista `AJUSTES`**
  - Formulario de preferencias persistido en `settings.json` (`AppSettings` / `ISettingsService`): `Nombre del Negocio / Almacén`, `Moneda Principal` (`USD`, `COP`, `EUR`) con conversión automática de precios a la tasa del día (`IExchangeRateService` / `DailyExchangeRateService` con caché diario y respaldo local sin conexión) y `Umbral de Bajo Stock` por defecto con propagación en vivo a inventario, ventas y formulario de producto.

- [x] **R10. Cierre de pruebas, limpieza y documentación**
  - Documentación principal sincronizada (`README.md`, `docs/Progress.md`, `docs/plan-refactor-ui-proveedores.md`, `docs/camino-a-sql.md`).
  - Barrido final de `50/50` pruebas automatizadas pasando, incluyendo flujo integral E2E del MVP 4 y guardia de fronteras Clean Architecture en todos los ViewModels.
  - Carpeta temporal `referencia/` eliminada tras completar la implementación y validación visual.

- [x] **N1. Tickets imprimibles 80 mm (extensión de R8)**
  - `IPrinterService` en `Application` y `WpfPrinterService` en `UI` con armado de `FlowDocument` (~278 DIPs, `PagePadding` mínimo y `ColumnWidth == PageWidth`) separado de `PrintDialog` para pruebas unitarias limpias.

- [x] **N2. Exportación PDF con QuestPDF (extensión de R8)**
  - `IPdfExportService` en `Application` y `QuestPdfExportService` en `Infrastructure` (`QuestPDF` con `LicenseType.Community` configurada una única vez en arranque/DI), reutilizando DTOs existentes y `CurrencyFormatter`.

- [x] **N3. Reportes Excel con ClosedXML (extensión de R8)**
  - `IExcelExportService` en `Application` y `ClosedXmlExcelExportService` en `Infrastructure` (`ClosedXML 0.105.1`), generando libros `.xlsx` formateados (`Valoración`, `Inventario`, `Rotación Baja`) con celdas numéricas reales, formato de moneda activo, totales y colores semánticos sin depender de fuentes de escritorio (`AdjustToContents`), integrados en `ReportsViewModel`/`ReportsView` e `InventoryViewModel`/`InventoryView`.

- [x] **N4. Migración a SQLite (MVP 5 — `docs/camino-a-sql.md`)**
  - `SqliteDataContext` (`tiendabodegas.db`, `Pooling=false`, `PRAGMA foreign_keys=ON`), `SqliteSchemaMigrator` (`SchemaVersions` v1 con `Suppliers`, `Products`, `StockMovements`, `Settings` y claves foráneas `ON DELETE RESTRICT`), repositorios SQLite detrás de `ISupplierRepository`/`IProductRepository`/`IStockMovementRepository`/`ISettingsRepository` y `JsonToSqliteMigrator` transaccional con conciliación de conteos/saldos y preservación de archivos JSON como respaldo.

- [x] **N5. Ruta en `%LOCALAPPDATA%\StockFlow`, backup y observabilidad (MVP 5)**
  - `AppDataPaths` (`%LOCALAPPDATA%\StockFlow` con promoción no destructiva de datos heredados), `IDatabaseBackupService`/`SqliteBackupService` (respaldo y restauración verificada con copia preventiva automática y UI en `Ajustes`), `IAppLogger`/`SerilogAppLogger` (`logs/stockflow-*.log`) y captura global de excepciones en `App.xaml.cs`.

- [x] **N6. Empaquetado y release (MVP 5)**
  - Binario `StockFlow.exe` (`AssemblyName=StockFlow`), instalador Inno Setup (`installer/StockFlow.iss`), script `scripts/publish-release.ps1`, capturas reales en `docs/screenshots/*.png` y `README.md` de release.

- [x] **N7. Decisión de versionado de `docs/` en `.gitignore`**
  - Retirada la exclusión `docs` de `.gitignore` para versionar documentación y capturas junto al código, manteniendo ignorados `bin/`, `obj/`, `artifacts/`, `publish/`, `installer/output/`, `*.log` y `*.docx`.

---

### ESPERA — Backlog diferido

- [x] **E1.** Retirado el código heredado sin uso (`Shipment`, `ShipmentStatus`, `DispatchManager`, `ShipmentPlanDto` y `PrinterService`).
- [x] **E2.** Modo oscuro (`ThemeService`, Claro/Oscuro/Sistema en `Ajustes` y botón rápido en barra superior) y ajustes avanzados de productos: sumar/restar stock directo desde la fila de inventario (`+/-1` y ajuste rápido por cantidad), registro e impresión de ticket de envío térmico 80 mm (`DispatchTicketWindow`, `WpfPrinterService.PrintDispatchTicket`) y reporte de modificaciones persistido en SQLite v4 (`ProductModifications`, vista previa filtrable en `Reportes` con exportación CSV, Excel y PDF).
- [x] **E2.5.** Gestión y rectificación de envíos: criterios propios de tarifa por distancia (km) y tiempo (min) configurables en `Ajustes` (`ShippingBaseFee`, `ShippingRatePerKm`, `ShippingRatePerMinute`), pestaña dedicada `ENVÍOS` (`DispatchesView`, tabla `Dispatches` en SQLite v5) con modalidad `Contra entrega` vs `Pago previo`, reserva inmediata de stock al crear en `Pendiente revisión`, aprobación exclusiva del empleador para habilitar la impresión del ticket 80 mm, detención ante comprobantes falsos y devoluciones con reintegro automático de stock y trazabilidad en `ProductModifications`.
- [ ] **E3.** *(Diferido: por ahora una sola tienda.)* Soporte multi-bodega / sucursales o motor SQL cliente-servidor si se requiere en el futuro.
- [x] **E4.** Autenticación, usuarios y roles reales: ventana Split-Screen (`LoginWindow`) con configuración inicial del empleador único (`Administrator`) y selección de moneda principal (`COP`/`USD`/`EUR`), gestión exclusiva de empleados (`Empleado`) en `Ajustes`, recordar último usuario, recuperación local con código temporal de 5 minutos (`recovery-code.txt`), hash PBKDF2-SHA256 con sal, tabla `Users` (migración v3), sidebar filtrado por rol y Licencia `MIT` (`LICENSE`).
- [x] **E5.** Funciones diferenciadas por empleado y empleador (`admin`) con trazabilidad por `UserGuid` inmutable (SQLite v7): cada usuario recibe un GUID único visible y copiable en `Ajustes`, en la barra superior y en la pestaña dedicada **`AUDITORÍA`** (`AuditView` / `AuditViewModel`, exclusiva del empleador); todas las ventas/movimientos (`StockMovements`), modificaciones de inventario (`ProductModifications`) y envíos (`Dispatches`) registran el GUID del actor sobre el **inventario compartido** (2 a 5 empleados operando simultáneamente sobre el mismo stock); los empleados ven su propio historial de ventas y no pueden crear/editar/eliminar productos ni proveedores, mientras el empleador filtra por empleado (GUID), categoría y rango de fechas (`Desde` / `Hasta`) y exporta CSV, Excel, PDF y un **paquete JSON portable** listo para un futuro servidor o PC dedicado de auditoría.
- [x] **E6.1.** Generación de códigos QR (normal y en tickets 80 mm): servicio `IQrCodeService` / `QrCoderService` (`QRCoder 1.9.0`, `PngByteQRCode` sin dependencias GDI+) y protocolo compacto `QrPayloadBuilder` (`SF:PRD|...`, `SF:ENV|...|HmacTag`, `SF:MOV|...|HmacTag`) con código de autenticación `HMACSHA256` de 8 caracteres (clave secreta de 256 bits por tienda persistida en SQLite v8 `SecurityKeys` mediante `IQrSigningKeyProvider` / `SqliteQrSigningKeyProvider`) legible como respaldo; QR embebido (30 mm, nivel ECC Q, `NearestNeighbor`) en tickets térmicos 80 mm de envío y venta, además del modal `QrCodePreviewWindow` accesible desde `Inventario` (QR de producto y QR personalizado/normal), `Envíos` (QR de confirmación) y `Ventas` (QR de comprobante) con guardado PNG, copia al portapapeles e impresión de etiqueta 80 mm.
- [x] **E6.2.** Lectura y autenticación de códigos QR: decodificación de imágenes PNG/JPG/BMP con `ZXing.Net 0.16.11` (`IQrDecoder` / `ZXingQrDecoder` + `IQrImageReader` / `WpfQrImageReader` vía `BitmapDecoder`), parser y validador `HMACSHA256` en tiempo constante (`CryptographicOperations.FixedTimeEquals`) en `QrPayloadBuilder` + `IQrScannerService` / `QrScannerManager` (rechaza SHA-256 sin clave y firmas de otras tiendas como `Tampered`) para QR de producto (`SF:PRD`), confirmación de envíos (`SF:ENV`), comprobantes (`SF:MOV`), código corto de respaldo de 8 caracteres (con o sin guion), SKU directo y textos/enlaces normales; modal `QrScannerWindow` con entrada auto-enfocada para lector USB/Bluetooth HID, carga de imagen, guía paso a paso en español claro, ubicación directa en `Inventario`/`Envíos` y confirmación directa de envíos restringida al empleador.
- [x] **E6.3.** Generación de códigos de barras (Code 128 / EAN-13): `IBarcodeService` / `ZXingBarcodeService` (`ZXing.Net 0.16.11`, codificador PNG en escala de grises sin dependencias GDI+, escalado entero sin difuminado y barras de guarda GS1), `BarcodeValueHelper` (cálculo y validación de dígito de control Módulo 10, derivación determinística EAN-13 interno prefijo GS1 `20` para SKUs alfanuméricos y validación ASCII de Code 128), modal `BarcodeLabelWindow` / `BarcodeLabelViewModel` accesible desde cada fila y la barra de herramientas de `Inventario` con vista previa de etiqueta blanca 21:1, selector de copias (1 a 30), exportación PNG, hojas A4 recortables en PDF individual o por lote (`QuestPdfExportService.GenerateBarcodeLabelsPdf`) e impresión térmica de etiquetas de estantería en 80 mm (`WpfPrinterService.PrintBarcodeLabel`).
- [x] **E6.4.** Lectura de códigos de barras: `IBarcodeDecoder` / `ZXingBarcodeDecoder` (`CODE_128`, `EAN_13`, `EAN_8`, `UPC_A`, `UPC_E`, `CODE_39`, `ITF`), `IBarcodeImageReader` / `WpfBarcodeImageReader`, `IBarcodeScannerService` / `BarcodeScannerManager` y modal `BarcodeScannerWindow` / `BarcodeScannerViewModel` accesible desde `Inventario` y `Ventas` con captura rápida por lector USB/Bluetooth HID, decodificación de foto, feedback en vivo al escribir a mano (progreso de dígitos EAN-13, detección de error en dígito de control y sugerencias clicables), venta rápida, ajustes de stock `+1`/`-1`/`Sumar cantidad` al vuelo, animación de apertura (`AnimationHelper.PlayScanResultReveal`) para lectura QR y barras, mejora tipográfica (`Segoe UI Variable` + `Cascadia Mono`) y nitidez ClearType sin difuminado por sombras en contenedores de contenido.
- [x] **E6.5.** Medios de pago configurables y crédito (base POS): activación por tienda en `Ajustes` de `Efectivo`, `Transferencia`, `Tarjeta`, `Addi`, `Sistecrédito` y `Crédito propio`, con porcentajes editables prellenados a referencia de mercado en Colombia (`6%` Addi y `5%` Sistecrédito + botón `Referencia 6% / 5%`), selector de `CreditFeeMode` (`Sumar al precio del cliente` como recargo visible con desglose en ticket 80 mm o `Descontar a la tienda` según política estándar de comisión por contrato) y referencia de aprobación obligatoria para `Addi` y `Sistecrédito` (`PaymentMethodType`, `PaymentMethodCatalog`); cartera básica de `Crédito propio` (`StoreCreditAccount`, `StoreCreditPayment`, `IStoreCreditRepository` / `SqliteStoreCreditRepository`, `IStoreCreditService` / `StoreCreditManager`, tablas `StoreCreditAccounts` y `StoreCreditPayments` en SQLite v9–v10, sección `CARTERA` en el sidebar con KPIs, saldo pendiente, abonos parciales, fecha límite, saldo manual y anulación controlada por administrador); integración en `Ventas` (`MovementFormWindow` + filtro y píldora de medio de pago), venta rápida por código de barras (`BarcodeScannerWindow`), `Envíos` (`DispatchTicketWindow` + anulación automática de crédito propio al detener o devolver un envío), tickets térmicos 80 mm (`WpfPrinterService`) y `Auditoría` por empleado (`EmployeeAuditManager` con ventas por medio de pago y abonos de cartera), cerrando con `118/118` pruebas en verde.
- [x] **E7.** Gráficos estadísticos avanzados en el Dashboard y depuración visual transversal Anti-Slop (`E7.1–E7.4`, aprobado manualmente en temas Light y Dark):
  - **E7.1–E7.3 (Dashboard analítico):** `GetDashboardAnalytics` en `IInventoryService`/`InventoryManager` (agrupación diaria <=31d y semanal >31d, exclusión de ajustes rápidos/restauraciones/envíos detenidos o devueltos/créditos anulados, alcance RBAC), `DashboardViewModel` (`7D/30D/90D`, `IsLoading`, `HasError`/`RetryLoadCommand`, `HasNoSalesData`/`GoToSalesCommand`) y gráficos nativos WPF en `DashboardView.xaml` (barras de tendencia, mix de medios de pago y top 5 productos), más 6 pruebas en `DashboardAnalyticsTests` (`326 -> 332`).
  - **E7.4 (Depuración visual transversal Anti-Slop en 5 lotes + refinamiento tema Light):**
    - *Lote 1 (Shell, cabecera y acceso):* barra superior simplificada en `MainWindow.xaml` (sin `SectionBreadcrumbBadge`), sidebar unificado con `SidebarNavButtonStyle` neutro y acento terracota único, y limpieza de `LoginBrandPanelControl`, `LoginWindow`, `SignInFormControl` y `LoginViewModel` (sin `BadgeText`, `WelcomeTitle`, `WelcomeMessage` ni `MutedLinkButtonStyle`).
    - *Lote 2 (Catálogo):* unificación de `InventoryView`, `SuppliersView`, `ProductFormWindow` y `SupplierFormWindow` con `TableIconButtonStyle`/`TableDeleteIconButtonStyle`, acciones secundarias agrupadas en menú contextual de fila y placeholders honestos.
    - *Lote 3 (Operación comercial):* unificación de `MovementsView`, `DispatchesView`, `StoreCreditsView` y sus modales (`MovementFormWindow`, `DispatchTicketWindow`, `ManualStoreCreditWindow`) conservando folios, fecha/hora, trazabilidad y lógica financiera intacta; corrección de regresión `MovementPagerArrowStyle` en el botón limpiar búsqueda de `MovementsView.xaml`.
    - *Lote 4 (Reportes, Ajustes y configuración inicial):* normalización de encabezados, filtros y tabulares en `ReportsView`, contraste AA (`Stone600Brush`) y limpieza de terminología técnica innecesaria en `SettingsView`/`SettingsViewModel`, eliminación de placeholders `Ej. 123456` en `InitialSetupFormControl` y corrección de etiqueta `mín. 8` en `PasswordRecoveryFormControl`.
    - *Lote 5 (Auditoría y confort visual Light):* simplificación de `AuditView` y sus 4 subcontroles (sin cajas de iconos arcoíris ni fondos pastel en filas normales; tintes reservados para reversiones y anulaciones críticas, conservando GUID, folios, fechas, eventos y detalles); refinamiento centralizado del tema Light en `Themes/Colors.xaml`, `Services/ThemeService.cs` y `Themes/Controls/DataGrid.xaml` (lienzo `#F1EFEA`, superficies `#FAF9F6`, filas alternas `#F4F3EF`, encabezados `#ECEAE4`, sidebar `#E8E5DF`, acento terracota `#A35D43`, tintas carbón cálido `#262320`/`#59544E`, tema Dark preservado sin cambios).
  - **Recursos XAML eliminados (10 en lotes 1 a 5, 0 referencias huérfanas verificadas):** `SidebarColorNavButtonStyle`, `CompactTableIconButtonStyle`, `CompactTableDeleteButtonStyle`, `MovementActionIconButtonStyle`, `MovementPagerArrowStyle`, `AmberActiveGlowEffect`, `BlueActiveGlowEffect`, `GreenActiveGlowEffect`, `RedActiveGlowEffect`, `AuditIconDismissButtonStyle` (además de `MutedLinkButtonStyle` y `SectionBreadcrumbBadge` en limpieza previa de cabecera/acceso).
  - **Pruebas agregadas y validación técnica:** `WpfVisualRegressionTests.cs` + `WpfTestResources.RunOnAppSta` (5 pruebas STA cubriendo vistas de catálogo/comerciales, navegación de las 9 secciones en `MainWindow`, `LoginWindow` en los 4 modos y 5 modales, `ReportsView`/`SettingsView` poblados, y `AuditView` con verificación programática WCAG AA >= 4.5:1 en Light). Resultado: compilación `0` errores / `0` advertencias; suite completa **`337/337`** en verde; cero cambios en lógica comercial, financiera, persistencia o seguridad; aprobación visual manual confirmada en Light y Dark.
- [ ] **E8.** Cierre de caja diario por empleado y consolidación de auditorías en red local (LAN): cuadre de ventas (efectivo/transferencias) por turno y por GUID de empleado, más importación/sincronización de paquetes JSON de auditoría en un equipo monitor del empleador sin interrumpir el trabajo de los demás empleados (reemplaza .NET MAUI mientras la app móvil no sea prioritaria).
- [ ] **E9.** Configuración inicial guiada (onboarding de tienda): asistente de primer arranque para configurar nombre y datos del negocio, moneda principal, tarifas base de envío, elegir entre catálogo vacío o datos de demostración, importar inventario inicial desde CSV/Excel y registrar opcionalmente los primeros empleados.

---

## 4. Decisiones confirmadas

1. **Almacén único y movimientos:** se retiran los **Traslados** multi-bodega; el sistema operará sobre un **único almacén** manteniendo **Entradas (compras/reposición)** y **Salidas (ventas/ajustes)**.
2. **Modelo de `Product` enriquecido:** se incorporarán `Category`, `SupplierId`, `PurchasePrice` (Precio Compra) y `SalePrice` (Precio Venta), manteniendo `MinStock`.
3. **Acciones por fila en Inventario:** se implementarán botones icono compactos de **Editar** y **Eliminar** en cada fila con fondo `#DCE8F3` (`cool-100`), fieles a la referencia visual.
4. **Orden de ejecución por necesidad técnica:** se avanzará de manera incremental respetando dependencias reales: `R0` (resguardo) → `R1` (tokens/tema global WPF) → `R2` (pivote de dominio Bodegas → Proveedores + pruebas en verde) → `R3` (shell y sidebar) → `R4` (`INVENTARIO`) → `R5` (`PROVEEDORES`) → `R6` (`VENTAS`), continuando después con el bloque **NECESARIO** (`R7–R10` y `N4–N7`).

---

## 5. Convenciones activas a respetar

- **Arquitectura:** Clean Architecture + MVVM estricta (`code-behind` sin lógica de negocio; ViewModels consumen solo interfaces de `Application`/`Domain` e `IDialogService`).
- **Idioma y documentación:** identificadores en inglés con comentarios XML (`/// <summary>`) en clases, constructores y métodos; textos visibles de UI, mensajes de error y documentación en español.
- **Compilación y pruebas:** `dotnet build TiendaBodegas.slnx` con `0` warnings/errores y `dotnet test TiendaBodegas.slnx` al 100% en cada bloque cerrado.
