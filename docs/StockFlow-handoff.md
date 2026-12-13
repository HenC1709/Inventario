# StockFlow — Handoff de refactorización

**Corte:** 12 de diciembre de 2026 (noche, hora local). Continuar desde este documento, sin repetir etapas terminadas.

## Contexto y objetivo
StockFlow es un sistema de gestión comercial en C#/.NET, WPF, MVVM y SQLite, actualmente alpha. Incluye inventario, códigos de barras/SKU, combos prearmados, cartera/crédito propio, envíos, auditoría, reportes, RBAC y tickets térmicos de 80 mm. El objetivo actual es terminar la reorganización estructural antes de continuar E7, E8 y E9 y discutir el futuro comercial del proyecto. No se conocen aquí las definiciones exactas de E7–E9: pedirlas al usuario cuando corresponda, no inventarlas.

El usuario trabaja en Windows y prefiere avanzar por etapas, validar personalmente y mantener PR pequeños. El agente de código implementa; ChatGPT ayuda a revisar informes, preparar prompts y checklists. No afirmar haber inspeccionado el repositorio si solo se dispone de informes.

## Método de trabajo
- Crear ramas independientes desde main actualizado; verificar que el PR anterior esté integrado.
- Aplicar Ponytail para organización simple y Anti-Slop en revisión final. No crear abstracciones innecesarias.
- Usar clases partial cuando las responsabilidades compartan estado; UserControls para dividir XAML conservando DataContext, recursos dinámicos, bindings, foco y teclado.
- Preservar contratos públicos, DI Singleton, comandos, notificaciones, RBAC, reglas de negocio y comportamiento.
- Compilar y ejecutar suite completa antes y después; entregar comparación de líneas, responsabilidades, hallazgos y checklist manual.
- Refactor primero, correcciones preexistentes en PR independiente. Priorizar seguridad, integridad y funcionamiento; mejoras menores al backlog. No convertir cada refactor en otra auditoría interminable.
- Esperar aprobación del usuario antes de avanzar. No dar por confirmado un merge o resultado automatizado no informado.

## Estado del plan
| Bloque | Estado |
|---|---|
| 1. Diccionarios de recursos | Completado y fusionado |
| 2. Vistas XAML | Tratado como completado en el seguimiento; verificar alcance exacto si hace falta |
| 3. ViewModels | 75% estructural: Inventory, Audit y Reports refactorizados; falta StoreCredits |
| 4. WpfPrinterService y SqliteSchemaMigrator | Pendiente |
| 5. AuthAndThemeTests | Pendiente |

### Bloques 1 y 2
- Controls.xaml: 1375 → 14 líneas; seis diccionarios Typography, CardsAndBadges, Buttons, Inputs, DataGrid, ModalsAndChrome. Fuentes DynamicResource. 261 pruebas aprobadas, validación manual completa.
- AuditView: 2827 → 319 líneas en archivo principal; controles KPI, filtros, grid, drawer y recursos. 261 pruebas, validación de resoluciones/DPI, foco, Escape, drawer responsive y bindings.
- LoginWindow: 1733 → 394; recursos compartidos y paneles de marca, setup, login, recuperación y clave. 261 pruebas, validación manual de setup, bloqueo, cambio de tema, foco y teclado. Discrepancia preexistente de texto de política de contraseña (6 vs 8) documentada, estado final no confirmado.
- El plan original también mencionaba InventoryView, StoreCreditsView, DispatchesView y MainWindow; no hay informes detallados de cada una en este handoff. No asumir cambios específicos sin comprobar.

## Bloque 3 — Historial
### InventoryViewModel — terminado según seguimiento
- Rama refactor/inventory-viewmodel. Principal 1391 → 378; FilteringAndPagination 376, CatalogAndStock 227, CodesAndExport 256. Total 1237 (-154). 261 pruebas iniciales.
- Hallazgos originales: ResetSessionState retenía cachés, orden y KPIs; escaneo de producto normal desde pestaña combos; SettingsChanged sin desuscripción. Se dio por cerrado el trabajo de inventario, pero no se dispone de informe individual de cierre de cada hallazgo.
- Eliminación segura: InitialStock enum=4, migración SQLite v21 reconstruye StockMovements por CHECK anterior, conserva columnas, índices y FK RESTRICT. Permite eliminación solo sin historial y stock cero o con única entrada inicial elegible, stock coincidente y sin dependencias comerciales. Compatibilidad legacy con nota exacta Stock inicial. Conserva auditoría ProductModifications. 273 pruebas reportadas en ese punto.
- Se detectaron problemas de consulta/edición de combos y salida que descontaba componentes sin stock. Usuario confirmó ambos solucionados y PR realizado. No se dispone del diff final. Distinguir combos prearmados (consumo al armar) de virtuales (consumo al vender), evitar doble descuento y validar atomicidad.
- Archivado/reactivación de productos aplazado como funcionalidad nueva.

### AuditViewModel — terminado, PR integrado según usuario
- Rama refactor/audit-viewmodel. Principal 1339 → 386; FilteringAndSearch 508, DetailDrawer 301, Exports 164. Total 1359 (+20). 278/278 pruebas antes y después; 0 errores/advertencias. Validación manual completa (35 comprobaciones).
- Rama fix/audit-session-reset: reset de cachés, KPIs, selecciones, filtros, drawer, menús y colecciones; notificaciones; _sessionVersion invalida búsqueda pendiente; DispatcherTimer de 220 ms detenido y desuscrito; SettingsChanged con método nombrado e IDisposable.
- Cuatro pruebas nuevas: reset completo, timer real STA y logout, transición Admin→Seller→Admin, SettingsChanged/Dispose. Usuario confirmó todas las comprobaciones y PR terminado. Línea base posterior confirmada por Reports: 282/282.
- ExportAuditPackageJson intencionalmente exporta historial portable por empleado y período, sin filtro de categoría/texto. No cambiar ese contrato.

### ReportsViewModel — refactor y correcciones probadas manualmente
- Rama refactor/reports-viewmodel. Principal 1127 → 268; PreviewAndFilters 311, InventoryExports 338, AuditExports 231. Total 1148 (+21). 282/282 pruebas antes/después; 0 errores/advertencias. Paridad pública reportada.
- Rama fix/reports-state-and-validation:
  - ResetSessionState completo: flags, fechas, filtros, selecciones, resúmenes, cinco colecciones y notificaciones.
  - ValidateEmployeeAuditDateRange y PopulateEmployeeAudit con retorno bool: bloquean generación/exportaciones CSV, Excel, PDF y JSON con Desde > Hasta antes de diálogo, sin falso éxito.
  - Manejo de InvalidOperationException en generación/exportaciones, preservando RBAC de servicios.
  - Filtros Armado de combo, Edición de combo, Desarme de combo y Cartera verificados contra registros reales.
  - CurrencyCode sincronizado con SettingsChanged nombrado e IDisposable, sin repoblar datos tras reset.
  - Exportaciones de baja rotación refrescan vista previa y datos (30 días).
  - Sin cambios de fórmulas financieras, precisión decimal, redondeos ni alcance JSON portable.
- Rendimiento: MainWindow reutiliza AuditView y ReportsView hasta OnClosed; transición coalescida en DispatcherPriority.Loaded (opacidad .84, offsetY 4, 85 ms). ReportsView limita altura de grids a 380 y usa virtualización de filas Recycling. Drawer de AuditView ajustado (offsetX 10, opacidad .55, 90 ms).
- Seis pruebas nuevas en ReportsViewModelValidationTests: reset, fechas inválidas, RBAC Seller, filtros, moneda/Dispose y coherencia baja rotación.
- Usuario confirmó pruebas manuales completas, cero problemas y mejor fluidez/FPS. No hay medición cuantitativa de rendimiento.
- **Punto exacto de reanudación:** confirmar si fix/reports-state-and-validation ya fue fusionado y si suite completa dio 288/288 (282 + 6, cifra esperada, no resultado explícito). Confirmar que vistas reutilizadas no retengan datos de sesión anterior. No repetir pruebas manuales ya aprobadas salvo esa comprobación específica si falta.

## Siguiente tarea: StoreCreditsViewModel
Una vez confirmado main actualizado, entregar al agente este prompt:

> Continuar bloque 3, refactorizando exclusivamente StoreCreditsViewModel en rama `refactor/store-credits-viewmodel` desde main.
>
> Aplicar Ponytail para dividir responsabilidades en clases partial cohesivas y Anti-Slop al final. Preservar contratos públicos, bindings, comandos, RBAC, ciclo de vida DI y reglas financieras/comerciales. No introducir servicios ni abstracciones innecesarias.
>
> Revisar preventivamente limpieza de estado, cachés, filtros, selecciones al logout; eventos, temporizadores y operaciones pendientes; saldos, abonos, fianzas, créditos propios, cancelaciones, reembolsos y liquidaciones; consistencia Cartera/Envíos/Inventario/Auditoría; precisión decimal, moneda, redondeos, comprobantes de 80 mm y prevención de operaciones duplicadas.
>
> No modificar reglas de negocio ni optimizar interfaz en esta rama. Documentar defectos preexistentes, diferenciando críticos de mejoras aplazables. Ejecutar compilación y suite antes/después. Entregar comparación de líneas, responsabilidades, paridad de contratos, hallazgos y checklist manual. Detenerse y esperar aprobación.

## Después de StoreCreditsViewModel
1. Cerrar bloque 3 tras pruebas manuales, PR y correcciones necesarias independientes.
2. Bloque 4: WpfPrinterService (separar builders de tickets y rasterización sin cambiar salida, medidas ni impresión); luego SqliteSchemaMigrator en PR separado, al final del bloque, preservando orden/versiones, transacciones, integridad FK, datos e índices. Probar migraciones con datos reales de prueba y rollback. No crear migraciones nuevas solo por reorganizar código.
3. Bloque 5: dividir AuthAndThemeTests por responsabilidad, conservando cobertura y descubrimiento de pruebas.
4. Cerrar refactor; revisar backlog aplazado y continuar E7, E8 y E9 según plan original del usuario.
5. Conversación dedicada al futuro de StockFlow: arquitectura, escalabilidad, distribución, licencias, comercialización y transición de alpha a producto comercial. No anticipar decisiones sin conocer requisitos.

## Antecedentes y riesgos transversales
- Auditoría previa AUD-001–038 completada según seguimiento; se aprendió a usar PR pequeños tras un cambio enorme. AUD-030 trató deltas de stock en transacción y reset de Singleton; AUD-031 cultura invariante, pruebas SQLite y migraciones.
- Repetición de resets incompletos en Inventory, Audit y Reports: revisar StoreCredits de forma preventiva, sin cambiar comportamiento en el PR de refactor.
- RBAC debe estar en servicios, no solo en visibilidad de UI. No confundir capturar excepción con autorización.
- Cartera: cancelación con pagos requiere reembolso explícito (RefundAndCancel); no alterar reglas sin autorización. Revisar coherencia de comprobantes y movimientos.
- Preferencia de producto: una instalación configurable por tipo de negocio, no seis aplicaciones independientes. Tickets personalizables, logo/NIT, vista previa PDF, QR de catálogo y verificación. Estos son contexto de futuro, no tareas del refactor actual.

## Instrucción para el nuevo chat
Lee este handoff y continúa desde el punto exacto de reanudación. No reinicies el plan ni vuelvas a solicitar pruebas ya confirmadas. Mantén respuestas en español, directas y con prompts listos para copiar cuando sean útiles. Si falta un dato esencial, pregunta solo por ese dato. El usuario quiere terminar el refactor y pasar al futuro del proyecto, no prolongar indefinidamente la auditoría.
