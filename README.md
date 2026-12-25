# StockFlow (`TiendaBodegas`)

Aplicación de escritorio para Windows (`.NET 10` / `WPF`) orientada a la gestión de inventario en almacén único, directorio de proveedores, ventas y movimientos, envíos con rectificación y comprobantes térmicos de 80 mm, cartera de crédito propio, códigos QR y de barras, auditoría por empleado, persistencia local SQLite con copias de seguridad verificadas y soporte multimoneda (`USD`, `COP`, `EUR`).

---

## Características principales

- **Arquitectura Clean Architecture + MVVM:** separación estricta entre `Domain`, `Application`, `Infrastructure` y `UI` (`CommunityToolkit.Mvvm` + `Microsoft.Extensions.DependencyInjection`), con control de acceso por roles (`Administrator` / `Seller`) aplicado en la capa de servicios (*fail-closed*).
- **Dashboard analítico e identidad visual sobria (E7):** gráficos nativos WPF de tendencia de ventas (`7D`, `30D`, `90D`), distribución por medio de pago y top 5 productos con alcance por rol, barra lateral unificada con acento terracota único, tema Claro en piedra cálida sin blanco puro (contraste WCAG AA `>= 4.5:1` y filas alternas en tablas) y tema Oscuro preservado.
- **Autenticación local y recuperación segura:** pantalla Split-Screen de acceso depurada, instalación inicial del administrador único con moneda base, hash `PBKDF2`, gestión de empleados en `Ajustes`, clave maestra de recuperación con hash, bloqueo progresivo y rotación de un solo uso (`AUD-001`), tema Claro/Oscuro y Licencia MIT (`LICENSE`).
- **Inventario unificado y combos de mercado:** 4 tarjetas KPI interactivas, barra de herramientas compacta con buscador siempre visible, panel desplegable de filtros (categoría, estado de stock y proveedor) con contador activo y limpieza rápida, menús agrupados de **Exportar** (`CSV` RFC-4180 y `Excel .xlsx`) y **Códigos** (`QR` y `códigos de barras`), armado independiente de **Combo de mercado** con vista previa en vivo de descuento por componente, bloqueo por stock insuficiente y descuento atómico al crear el producto combo, ordenamiento multipágina y paginación adaptativa al alto de ventana.
- **Códigos QR y códigos de barras:** generación e impresión de etiquetas `Code 128` y `EAN-13` (hojas PDF y etiquetas térmicas) y códigos QR autenticados con `HMAC-SHA256` (`QRCoder`), además de lectura por lector USB, entrada manual o imagen `PNG`/`JPG` (`ZXing.Net`).
- **Directorio de proveedores:** códigos `PRV-XX`, estados (`Activo` / `En revisión`), formularios validados con `INotifyDataErrorInfo` y bloqueo de eliminación cuando existen productos vinculados.
- **Ventas, movimientos y medios de pago:** vista renovada de `Movimientos de inventario` con 3 tarjetas KPI (`Ventas del día`, `Entradas`, `Salidas`), buscador en vivo, filtros por fecha/tipo/método de pago/empleado, tabla paginada con acciones rápidas (`QR`, impresión 80 mm y menú de fila) y menú compacto de acciones secundarias; soporte para Efectivo, Transferencia, Tarjeta, Addi, Sistecrédito y Crédito Propio con cálculo configurable de comisiones.
- **Envíos y rectificación:** flujo de envío pendiente de revisión, aprobación administrativa, despacho, detención o devolución logística con reintegro automático de stock, separación explícita entre estado logístico y financiero (`Registrar cobro` y `Registrar reembolso` con diálogo modal de medio efectivo, trazabilidad de responsable/fecha y protección conservadora de envíos históricos pre-v29), validación segura y copia aislada de comprobantes en `%LOCALAPPDATA%\StockFlow\proofs\` con visor interno de imágenes (`AUD-004`), y separación explícita del domicilio pagado al repartidor en ingresos netos y tickets térmicos (`AUD-008`).
- **Cierre de caja por turno (E8.1):** conciliación por empleado de ventas POS, cobros y reembolsos efectivos de envíos (por fecha, responsable y medio real), abonos, excedentes y reembolsos de saldo a favor de Cartera, base inicial, continuidad entre turnos y días comerciales, historial inmutable en Auditoría y ticket térmico de 80 mm.
- **Cartera de Crédito Propio y líneas de crédito (E8.2):** líneas de crédito gobernadas por el propietario con cupos autorizados, aumentos programados, solicitudes de autorización, identificación obligatoria estructurada (`CC` o `PPT`), financiación con tope legal E.A., días de gracia unificados para morosidad, plan de cuotas seleccionable (`Mensual` 1 a 12 o `Quincenal` 1 a 24), formateo de miles con punto (`NumericGroupingBehavior` + `MonetaryInputParser`), abonos, saldos a favor, conversión monetaria integral y sincronización estricta con envíos (`AUD-006`, `AUD-007`).
- **Reportes y auditoría por empleado:** valoración por categoría (`CSV`, `PDF` y `Excel`), inventario general (`PDF` y `Excel`), auditoría de baja rotación a 30 días, historial de cierres de caja y seguimiento por empleado con `UserGuid` inmutable (`QuestPDF`, `ClosedXML` y paquete `JSON`).
- **Multimoneda con tasa diaria e integridad contable:** conversión atómica entre `USD`, `COP` y `EUR` mediante `DailyExchangeRateService` (API primaria, respaldo secundario, caché diario y modo sin conexión) sobre productos, líneas de crédito, solicitudes, ventas financiadas y saldos activos, preservando en su moneda original los registros históricos inmutables (`AUD-003`).
- **Persistencia SQLite, transacciones y diagnósticos:** base de datos local en `%LOCALAPPDATA%\StockFlow\tiendabodegas.db` (esquema versionado `v29` en modo `WAL`), unidad de trabajo `SqliteUnitOfWork` con transacciones `BEGIN IMMEDIATE` multi-repositorio (`AUD-002`), migración automática desde JSON legado, copias de seguridad/restauración en *staging* (`backups/pre-restore-*.db`), logging diario UTF-8 con `Serilog` (`logs/stockflow-*.log`) y captura global de excepciones.

---

## Capturas de pantalla

> Las capturas actuales corresponden a la versión base `1.0.0`. Se regenerarán al finalizar toda la remediación de la auditoría técnica y los ajustes visuales pendientes.

### Inventario de Productos
![Inventario de Productos](docs/screenshots/inventario.png)

### Dashboard General
![Dashboard General](docs/screenshots/dashboard.png)

### Proveedores
![Proveedores](docs/screenshots/proveedores.png)

### Registro de Ventas y Salidas
![Registro de Ventas y Salidas](docs/screenshots/ventas.png)

### Reportes y Auditoría
![Reportes y Auditoría](docs/screenshots/reportes.png)

### Ajustes, Almacenamiento y Respaldos
![Ajustes del Sistema](docs/screenshots/ajustes.png)

---

## Estructura de la solución

- `src/TiendaBodegas.Domain`: entidades (`AppSettings`, `CashClosure`, `CreditAuthorizationRequest`, `CustomerCreditLine`, `DispatchOrder`, `Product`, `ProductModification`, `StockMovement`, `StoreCreditAccount`, `StoreCreditPayment`, `StoreCreditSaleItem`, `Supplier`, `User`), value objects (`CustomerDocumentId`, `InstallmentScheduleCatalog`), enumeraciones e interfaces de repositorio y `IUnitOfWork`.
- `src/TiendaBodegas.Application`: servicios de negocio (`AuthManager`, `CashClosureManager`, `CatalogManager`, `CustomerCreditManager`, `DispatchManager`, `EmployeeAuditManager`, `InventoryManager`, `QrScannerManager`, `SettingsManager`, `StoreCreditManager`, `UserManager`), validadores y utilidades (`MonetaryInputParser`, `PaymentMethodCatalog`, `ProofFileValidator`, `QrPayloadBuilder`, `RolePermissions`, `InventoryCsvExporter`), DTOs e interfaces.
- `src/TiendaBodegas.Infrastructure`: resolución de rutas de usuario (`AppDataPaths`), SQLite (`SqliteDataContext`, `SqliteSchemaMigrator` v29, `SqliteUnitOfWork`, repositorios SQLite, `SqliteBackupService`, `JsonToSqliteMigrator`), almacenamiento aislado de comprobantes (`LocalProofStorageService`), códigos QR/barras (`QrCoderService`, `ZxingQrImageReader`, `ZxingBarcodeService`), exportación PDF (`QuestPdfExportService`), exportación Excel (`ClosedXmlExcelExportService`), tasa de cambio (`DailyExchangeRateService`) y logging (`SerilogAppLogger`).
- `src/TiendaBodegas.UI`: proyecto WPF (`StockFlow.exe`, `net10.0-windows`, v`1.1.0`) con temas Claro/Oscuro (`Themes/`, `IThemeService`/`ThemeService`), comportamientos (`Behaviors/`), convertidores (`Converters/`), impresión térmica (`WpfPrinterService`), visor interno de comprobantes (`ImagePreviewWindow`), manejo global de errores (`App.xaml.cs`), ViewModels y vistas XAML.
- `tests/TiendaBodegas.Tests`: suite automatizada `xUnit` (`368/368` pruebas en `57` archivos, incluyendo pruebas de regresión visual WPF en STA en temas Claro y Oscuro, concurrencia, migración v29 y verificación programática de contraste WCAG AA, `0` advertencias y `0` errores).
- `installer/StockFlow.iss` y `scripts/publish-release.ps1`: automatización de publicación Release, paquete portable `.zip` e instalador Windows con Inno Setup 6.
- `AUDIT_REPORT.md`: informe completo de la auditoría técnica (35 hallazgos confirmados, 3 potenciales y 11 controles conformes).

---

## Almacenamiento local y respaldos

- **Base de datos activa:** `%LOCALAPPDATA%\StockFlow\tiendabodegas.db` (esquema relacional versionado en `SchemaVersions` **v29** en modo `WAL` con claves foráneas activas).
- **Comprobantes aislados:** `%LOCALAPPDATA%\StockFlow\proofs\` (copia validada por extensión y *magic bytes* para archivos `PNG`, `JPG` y `PDF`).
- **Promoción automática:** si `%LOCALAPPDATA%\StockFlow` está vacío al iniciar y existen datos previos en `bin/.../data/` o `%LOCALAPPDATA%\TiendaBodegas`, los archivos se copian automáticamente conservando el origen como respaldo; los `.json` heredados se importan mediante `JsonToSqliteMigrator`.
- **Copias de seguridad:** desde **Ajustes → Almacenamiento Local y Copias de Seguridad** (solo Administrador) se pueden crear y restaurar respaldos `.db`, con copia preventiva automática en `%LOCALAPPDATA%\StockFlow\backups\`.
- **Logs de diagnóstico:** archivos diarios UTF-8 en `%LOCALAPPDATA%\StockFlow\logs\stockflow-YYYYMMDD.log` (retención de 14 días).

---

## Compilación, ejecución y pruebas

La solución está definida en `TiendaBodegas.slnx`.

```powershell
# Compilar toda la solución
dotnet build TiendaBodegas.slnx

# Ejecutar la aplicación WPF (StockFlow)
dotnet run --project src/TiendaBodegas.UI

# Ejecutar todas las pruebas automatizadas (368/368)
dotnet test TiendaBodegas.slnx
```

---

## Empaquetado y release (Windows x64)

```powershell
# Generar compilación Release self-contained, paquete portable .zip, instalador (si Inno Setup 6 está instalado) y SHA256SUMS.txt
powershell -ExecutionPolicy Bypass -File scripts/publish-release.ps1 -Version 1.1.0

# Opcional: firmar con Authenticode usando certificado .pfx o huella del almacén de Windows
powershell -ExecutionPolicy Bypass -File scripts/publish-release.ps1 -Version 1.1.0 -SignCertPath C:\certs\stockflow.pfx -SignCertPassword "<clave>" -RequireSignature
```

Salidas generadas en `artifacts/release/`:
- `StockFlow-1.1.0-win-x64.exe`
- `StockFlow-1.1.0-win-x64-portable.zip`
- `StockFlow-Setup-1.1.0-win-x64.exe` (compilado desde `installer/StockFlow.iss` cuando `ISCC.exe` está disponible en el equipo, con `SignTool` y `SignedUninstaller` cuando se firma)
- `SHA256SUMS.txt` (sumas SHA-256 de todos los artefactos generados)

---

## Estado del roadmap

### Etapas base completadas (`MVP 1`–`MVP 5`, `R0`–`R10`, `N1`–`N7`)
- [x] **R0–R10 (MVP 4):** refactor visual base, pivote a proveedores en almacén único, 6 secciones operativas, tasa de cambio diaria y pruebas E2E.
- [x] **N1. Tickets imprimibles (80 mm):** `IPrinterService` + `WpfPrinterService` (`FlowDocument`).
- [x] **N2. Exportación PDF:** `IPdfExportService` + `QuestPdfExportService` (`QuestPDF` Community).
- [x] **N3. Reportes Excel:** `IExcelExportService` + `ClosedXmlExcelExportService` (`ClosedXML`).
- [x] **N4. Migración a SQLite:** esquema versionado inicial, repositorios SQLite y `JsonToSqliteMigrator`.
- [x] **N5. `%LOCALAPPDATA%\StockFlow`, backup y observabilidad:** `AppDataPaths`, `SqliteBackupService` con UI en Ajustes, `SerilogAppLogger` y manejo global de excepciones.
- [x] **N6. Empaquetado y release:** binario `StockFlow.exe`, `installer/StockFlow.iss`, `scripts/publish-release.ps1`, capturas base en `docs/screenshots/` y `README.md`.
- [x] **N7. Versionado de `docs/`:** documentación técnica y capturas habilitadas para seguimiento en Git desde `.gitignore`.

### Evolución funcional y backlog (`E1`–`E6`)
- [x] **E1.** Retirado el código heredado sin uso y estabilizado el flujo de envíos con rectificación (`DispatchOrder` + `DispatchManager`).
- [x] **E2.5–E3.** Módulo de envíos con verificación de comprobantes, medios de pago (`Addi`, `Sistecrédito`, `Crédito Propio`), cartera de clientes y auditoría por empleado con `UserGuid`.
- [x] **E4.** Autenticación local, usuarios y roles reales (`Administrator` / `Seller`), tema Claro/Oscuro y **Licencia MIT** (`LICENSE`).
- [x] **E5 (Códigos QR y de barras).** Generación y lectura de códigos QR autenticados con `HMAC-SHA256` (`QRCoder` + `ZXing.Net`) y estudio/escáner de códigos de barras `Code 128` / `EAN-13`.
- [x] **UX Inventario y Crédito Propio.** Refactorización visual de la barra de acciones y filtros agrupados de **Inventario** (menús **Exportar**, **Códigos** y **Filtros**), corrección de bordes redondeados en botones, selector `CC`/`PPT` obligatorio, cuotas diferidas (`Mensual` 1–12 / `Quincenal` 1–24), monto mínimo `$300.000 COP` y separador de miles automático con punto.
- [x] **E7 (Analítica avanzada y depuración visual).** Gráficos nativos WPF en el Dashboard (`7D`, `30D`, `90D`, mix de medios de pago y top 5 productos), depuración visual transversal en 5 lotes, refinamiento centralizado del tema Claro en piedra cálida (WCAG AA `>= 4.5:1`) y pruebas visuales WPF en STA (`337/337` en verde).
- [x] **E8.1 (Cierre de caja por turno y conciliación financiera de envíos).** Aprobación técnica cerrada (`0` errores, `0` advertencias, `368/368` pruebas, migración SQLite `v29` no destructiva y cobertura STA en Claro y Oscuro): conciliación por empleado con base inicial, continuidad entre turnos y días comerciales, desacoplamiento definitivo entre logística y cobro/reembolso de envíos (`Registrar cobro` y `Registrar reembolso`), prevención atómica de duplicados bajo concurrencia, protección conservadora de envíos históricos pre-v29, historial inmutable en Auditoría y ticket térmico de 80 mm. Pendiente aceptación manual interactiva del operador y consolidación en Git.
- [x] **E8.2 (Líneas de crédito gobernadas por propietario y ventas financiadas).** Aprobación técnica cerrada (`0` errores, `0` advertencias, `368/368` pruebas): cupos autorizados, aumentos programados, solicitudes de autorización, ventas financiadas con tasa legal E.A., consistencia de morosidad con días de gracia unificados, conciliación de saldos a favor en cierre de caja y conversión monetaria integral transaccional preservando cierres históricos. Pendiente aceptación manual interactiva del operador y consolidación en Git.
- [ ] **E8.3 y E8.4.** Pendientes hasta finalizar la aceptación manual interactiva de E8.1/E8.2 y consolidar los cambios en Git.
- [ ] **E2.** Soporte multi-bodega / sucursales o motor SQL cliente-servidor.
- [ ] **E6.** Versión web.

#### Limitaciones aceptadas al cierre técnico de E8.1 y E8.2
- Tratamiento conservador de envíos históricos pre-v29 (`Histórico: cobro sin verificar`) durante la etapa de desarrollo para impedir doble contabilización sin fabricar fechas ni responsables.
- Incompatibilidad local de NumPy en el entorno de Graphify, considerada ajena al funcionamiento de StockFlow.
- Aceptación manual interactiva pendiente por parte del operador antes de iniciar E8.3.

---

## Auditoría técnica y estado de remediación (`AUDIT_REPORT.md`)

En diciembre de 2026 se realizó una auditoría técnica estática con cinco revisores especializados en seguridad, persistencia/concurrencia, lógica de negocio, UI/MVVM y pruebas, evaluando las cinco skills de referencia AWS solicitadas (`aws-security`, `aws-auth`, `aws-database`, `aws-well-architected-review` y `troubleshooting-application-failures`):

- **Aplicabilidad de skills AWS:** se confirmó que StockFlow es una aplicación Windows 100 % local sin SDKs, recursos ni infraestructura en AWS (0 referencias en el código). Las cinco skills de nube quedaron documentadas como no aplicables en `AUDIT_REPORT.md`, aplicando en su lugar controles equivalentes de seguridad local, integridad transaccional, arquitectura Clean/MVVM y calidad de pruebas.
- **Resultado del diagnóstico:** **35 hallazgos confirmados** (`3` Críticos, `13` Altos, `15` Medios, `4` Bajos), `3` potenciales y `11` controles conformes.

### Avance de remediación (35 de 35 confirmados y 3 de 3 potenciales resueltos)

#### Críticos (`3 / 3` completados)
- [x] **AUD-001:** Clave maestra de recuperación con hash `PBKDF2`, anti-enumeración de usuarios, bloqueo progresivo y rotación de un solo uso (Migración `v11`).
- [x] **AUD-002:** Transacciones atómicas multi-repositorio mediante `IUnitOfWork` / `SqliteUnitOfWork` (`BEGIN IMMEDIATE`) en operaciones compuestas de inventario, envíos, cartera y moneda.
- [x] **AUD-003:** Integridad contable multimoneda con snapshot de `UnitPrice` y `CurrencyCode` en tablas financieras y conversión atómica en cambio de divisa (Migración `v12`).

#### Altos (`13 / 13` completados)
- [x] **AUD-004:** Validación de comprobantes por extensión + *magic bytes*, bloqueo de rutas UNC, copia aislada en `proofs/` y visor interno `ImagePreviewWindow`.
- [x] **AUD-005:** Control de acceso `RBAC` *fail-closed* en servicios y ViewModels, resolución diferida de `MainViewModel` tras autenticación y persistencia separada de tema.
- [x] **AUD-006:** Parser monetario unificado (`MonetaryInputParser`) + formateo en vivo con punto de miles (`NumericGroupingBehavior`) sin pérdida `1000×` en `COP`/`USD`/`EUR`.
- [x] **AUD-007:** Sincronización transaccional entre envíos y Crédito Propio con reembolsos/notas crédito automáticas al detener o devolver envíos y bloqueo de anulaciones manuales inconsistentes.
- [x] **AUD-008:** Exclusión del domicilio pagado al repartidor (`ShippingPaidByCustomerOnDelivery`) en `NetAmount` de `DispatchOrder`/`StockMovement` y separación explícita en el ticket térmico de 80 mm (`COBRAR PRODUCTOS` vs. `Domicilio ref.`).
- [x] **AUD-009:** Generación transaccional de código `PRV-XX` en `SqliteSupplierRepository.Add` sin colisiones ni mutación previa al `Commit`.
- [x] **AUD-010:** Restauración segura de respaldos en *staging* antes de sobrescribir la BD viva y sincronización/cierre de sesión de `AuthManager`.
- [x] **AUD-011:** Corrección de falsos positivos `Tampered` en verificación QR (SKUs con `|` o editados) y fallback para SKUs hexadecimales de 8 caracteres.
- [x] **AUD-012:** Migración completa de columnas, validación de nulos y `Trim()` de `SKU` en `JsonToSqliteMigrator`.
- [x] **AUD-013:** Serialización de operaciones críticas en `SettingsViewModel.SaveSettingsAsync()` frente a respaldo, restauración y cambio de tema.
- [x] **AUD-014:** Eliminación de fugas de memoria WPF en ciclos login/logout (`MainWindow` y cadena `SettingsManager` → `LoginViewModel` → `LoginWindow`).
- [x] **AUD-015:** Corrección de `App.OnDispatcherUnhandledException` bajo `OnExplicitShutdown` y cierre controlado de `Serilog`.
- [x] **AUD-016:** Aislamiento de llamadas HTTP externas y estado estático compartido en pruebas unitarias.

#### Medios (`15 / 15` completados)
- [x] **AUD-017:** Bloqueo progresivo en login, política reforzada de contraseñas y mitigación de *timing side-channel*.
- [x] **AUD-018:** Saneamiento contra inyección de fórmulas CSV/DDE (`=`, `+`, `-`, `@`) en todas las exportaciones CSV.
- [x] **AUD-019:** Protección de clave HMAC-SHA256 de QR (DPAPI/aislamiento), endurecimiento de verificación y parseo seguro.
- [x] **AUD-020:** Límite de tamaño en respuestas HTTP, cotas de sanidad en tasas de cambio y retiro de dependencias `@latest`.
- [x] **AUD-021:** Modo `WAL` en SQLite, `Mutex` de instancia única y arranque/seed serializado.
- [x] **AUD-022:** Preservación de comisiones `0%` válidas y endurecimiento de FKs, `UNIQUE`, `CHECK` e índices en migraciones SQLite (`v15`).
- [x] **AUD-023:** Persistencia de `ShippingFee` y `MovementOriginType` en `StockMovement` para evitar distorsión de `NetAmount` y filtrado de mermas como Efectivo.
- [x] **AUD-024:** Columna `MONTO` en auditoría Excel/PDF, contabilización de cobros de cartera en resumen por empleado y filtrado por `OriginType`.
- [x] **AUD-025:** Validación de `Enum.IsDefined`, `InstallmentMethods` y medios habilitados en `Settings` para abonos de cartera, normalización de decimales por moneda y liquidación limpia de saldos extendidos desde UI.
- [x] **AUD-026:** Retiro de la ruta heredada `InventoryManager.RegisterDispatch` y su fallback en UI, y separación de `DispatchId` y `MovementId` en `DispatchTicketDto` (QR, ticket 80 mm y auditoría consistentes).
- [x] **AUD-027:** Manejo controlado de `ArgumentException` en `BarcodeLabelViewModel`, `FormatException`/`FileFormatException` en escáneres de imagen, protección contra overflow de 32 bits en decodificadores ZXing y validación UTF-8 / captura de `DataTooLongException` en `QrCoderService`.
- [x] **AUD-028:** Manejo controlado de fallos de impresión (`ReportsViewModel`, `DispatchesViewModel`), reintento breve en portapapeles ante `COMException` y captura de `Win32Exception` en `DialogService`/ViewModels, traducción de violaciones FK (SQLite Error 19) en repositorios de catálogo y promoción atómica `.promoting` en `AppDataPaths`.
- [x] **AUD-029:** Protección contra mutación cross-thread de `Toasts` durante el cierre del `Dispatcher` en `ToastService` y reintento seguro de `UpdateSettingsAsync` sin re-registrar al administrador en `LoginViewModel.SubmitAsync`.
- [x] **AUD-030:** Purga completa de estado, filtros y búferes de contraseñas/claves en ViewModels Singleton al cerrar o cambiar sesión (`ResetSessionState()` en `MainViewModel.Logout()`/`StartSession()`) y recálculo del delta de stock en vivo dentro de la transacción en `ProductFormViewModel.Save()`.
- [x] **AUD-031:** `CultureInfo.InvariantCulture` en `MovementTextFormatter` y `WpfPrinterService`, migración de las 4 clases núcleo de pruebas a SQLite real, `SqliteConnection.ClearAllPools()` en `Dispose()` de todas las pruebas SQLite, eliminación de `Task.Delay(350)` en `AuthAndThemeTests` y nuevas pruebas de cultura (`de-DE`), migración incremental `v1` a `v19` y resiliencia de `DailyExchangeRateService` (`248/248` pruebas).

#### Bajos (`4 / 4` completados) y Potenciales (`3 / 3` completados)
- [x] **AUD-032:** Validación explícita de `PaymentMethod`/`SalePaymentMethod` y `Enum.IsDefined` en `DispatchManager`, confirmación obligatoria antes de aplicar tasas de cambio offline de referencia (`allowFallbackRate`) en `SettingsManager`/`SettingsViewModel` y preservación de decimales fraccionarios en `COP` dentro de exportaciones Excel (`ClosedXmlExcelExportService`).
- [x] **AUD-033:** Consultas SQL agregadas (`COUNT(*)`, `SUM(...) GROUP BY`, `MAX(Date)`) en repositorios SQLite de envíos, cartera y movimientos, caché con filtrado en memoria en `DispatchesViewModel` y `StoreCreditsViewModel` sin escaneos por tecla, y lanzamiento de `InvalidDataException` ante `UserGuid` corrupto en `SqliteUserRepository.MapUser`.
- [x] **AUD-034:** Eliminación de la entidad sin uso `Domain/Entities/Inventory.cs` y del registro muerto de `JsonDataContext` en DI, `IDisposable` en `SettingsViewModel`, abstracción `IThemeService` inyectada en `LoginViewModel` y uso directo de `CurrencyFormatter` en `AuditViewModel`, `DispatchesViewModel` e `InventoryViewModel`.
- [x] **AUD-035:** Propagación de `$Version` hacia MSBuild e Inno Setup, soporte de firma Authenticode (`signtool.exe` / `SignedUninstaller`) y generación automática de `SHA256SUMS.txt` en `scripts/publish-release.ps1` e `installer/StockFlow.iss`, más actualización integral de `README.md`.
- [x] **AUD-036:** Límites de archivo (`15 MB`), resolución (`8192 × 8192 px`) y aritmética `checked` en `WpfQrImageReader` y `WpfBarcodeImageReader`, más migración SQLite `v20` (`UX_Users_SingleAdmin`) y transacción `BEGIN IMMEDIATE` en `AuthManager.RegisterInitialAdministrator`.
- [x] **AUD-037:** Persistencia de `DueDate` como fecha calendario `yyyy-MM-dd` sin offset de zona horaria, validación de filas afectadas en `Update(...)` de repositorios SQLite, promoción atómica de sidecars `-wal`/`-shm` en `AppDataPaths` y staging previo de respaldos en `SqliteBackupService`.
- [x] **AUD-038:** Verificación de `PooledConnectionLifetime` en `DailyExchangeRateService` y captura controlada de `InvalidOperationException` dentro de `ReportsViewModel.PopulateEmployeeAudit()` y `PopulateModificationsReport()`.

---

## Convenciones activas del proyecto

- **Arquitectura:** Clean Architecture + MVVM estricta (`code-behind` sin lógica de negocio; ViewModels consumen solo interfaces de `Application`/`Domain` e `IDialogService`).
- **Idioma y documentación:** identificadores en inglés con comentarios XML (`/// <summary>`) en clases, constructores y métodos; UI y documentación en español; conservar las claves `[JsonPropertyName]` existentes.
- **Notas WPF:** al usar `<UseWPF>true</UseWPF>`, importar explícitamente `using System.IO;` en UI y pruebas cuando se utilicen `Path`, `File` o `Directory`.
