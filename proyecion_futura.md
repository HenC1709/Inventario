# Proyección futura del módulo de auditoría de StockFlow

Este documento registra la hoja de ruta de funcionalidades empresariales propuestas para la evolución del módulo de auditoría, distinguiendo las capacidades ya cubiertas en el refactor UI/UX actual de las mejoras que requieren cambios posteriores en dominio, persistencia o servicios de exportación.

## Tabla de funcionalidades y prioridades

| Funcionalidad | Prioridad | Estado actual | Notas técnicas y alcance pendiente |
|---|---:|---|---|
| Búsqueda por comprobante, SKU o cliente | Alta | Implementada | Disponible en `AuditViewModel` con debounce en memoria (220 ms) sobre empleado, GUID, SKU, cliente, referencia, comprobante e ID de crédito (`#CR-...`). |
| Panel lateral de detalles (Drawer) | Alta | Implementada | Disponible en `AuditView` al seleccionar cualquier evento, con modo acoplado en pantallas amplias y superpuesto en resoluciones compactas o escalado 125 % / 150 %. |
| Historial anterior y posterior | Alta | Implementada (parcial por datos actuales) | Muestra comparación visual de saldo/estado para `StoreCreditAuditEntry` y tabla `Campo / Anterior / Posterior` para stock en `ProductModification`. Pendiente estructurar cambios de precio, nombre o estado de producto en base de datos para mostrarlos sin parsear `Notes`. |
| Filtros por operaciones críticas | Alta | Implementada | Pestaña dedicada `Operaciones críticas` que aísla anulaciones, reversiones, reembolsos, reactivaciones, liquidaciones, devoluciones de saldo a favor, ajustes manuales y envíos detenidos/devueltos. |
| Exportar únicamente resultados filtrados | Alta | Parcial | CSV, Excel y PDF exportan los eventos filtrados actuales; el paquete JSON exporta un paquete integral por empleado y fechas incluyendo todas las categorías. Pendiente agregar opción explícita en JSON y completar columna `Monto` en Excel y PDF (ver hallazgo `AUD-024` en `AUDIT_REPORT.md`). |
| Registro de las exportaciones de auditoría | Alta | Pendiente | Requiere nueva entidad/tabla SQLite (`AuditExportLogs`) que registre fecha, usuario (GUID), formato exportado, filtros aplicados y cantidad de eventos exportados para trazabilidad de auditoría sobre la propia auditoría. |
| Historial de operaciones relacionadas | Media | Pendiente | Permitir consultar desde el drawer toda la cadena vinculada a un mismo crédito (`#CR-...`), envío (`#ENV-...`) o producto (`ProductId`), enlazando creación, abonos, reversiones y liquidación. |
| Personalización de columnas | Media | Pendiente | Selector de columnas visibles y orden personalizado en los DataGrids de auditoría (por ejemplo mostrar/ocultar GUID completo, moneda, método de pago o notas). |
| Persistencia de preferencias visuales | Media | Pendiente | Guardar en configuración local del usuario la pestaña preferida, anchos/visibilidad de columnas, preset de fechas habitual y estado del panel lateral. |
| Ver JSON original del evento | Media | Pendiente | Incorporar una pestaña o sección expandible de solo lectura dentro del drawer con el payload JSON serializado del evento y botón para copiarlo, útil para soporte y auditoría técnica externa. |
| Gráfico de actividad por empleado | Baja | Pendiente | Visualización compacta de volumen de operaciones o monto de ventas por empleado en el período filtrado, únicamente cuando responda una pregunta operativa concreta y sin reducir el espacio del DataGrid. |

## Criterios para futuras iteraciones

- **Sin alterar integridad financiera ni RBAC:** cualquier incorporación de nuevas tablas (`AuditExportLogs`, historial estructurado de cambios de producto) debe implementarse mediante migración SQLite versionada, cobertura de pruebas y control de permisos administrativos.
- **Alineación con `AUDIT_REPORT.md`:** coordinar la unificación de columnas de exportación (`Monto` y moneda en Excel/PDF) y el rendimiento de consultas paginadas con las correcciones planificadas en `AUD-024` y `AUD-033`.
