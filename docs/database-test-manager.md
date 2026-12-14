# StockFlow - Database Test Manager

Herramienta auxiliar de desarrollo para administrar bases SQLite de prueba de StockFlow de forma aislada, sin tocar la base habitual de producción (`%LOCALAPPDATA%\StockFlow`).

## 1. Cómo ejecutar la herramienta

Desde la raíz del repositorio en PowerShell:

```powershell
.\scripts\test-db.ps1
```

La primera ejecución compila automáticamente el auxiliar `.NET 10` (`tools/StockFlow.TestDbCli`) y crea el entorno local en `.local/test-db/` (excluido por `.gitignore`). No requiere permisos de administrador ni herramientas externas.

## 2. Crear y seleccionar una base de prueba

- **Base vacía (`[1]`):** crea una base con el esquema vigente (consultado dinámicamente), `InitialSeedCompleted = 1` y **0 usuarios, 0 proveedores y 0 productos**. Ideal para probar el registro inicial de administrador y la configuración desde cero.
- **Cambiar base activa (`[7]`):** lista todas las bases de `.local/test-db/databases/`, su versión de esquema, tamaño y estado (`Disponible` / `En uso`), y permite marcar la base activa.
- **Iniciar StockFlow (`[4]`):** valida el aislamiento, muestra la ruta exacta de `tiendabodegas.db` y ejecuta `StockFlow.exe --data-dir "<ruta-absoluta>"`.

## 3. Generar datos ficticios coherentes

La opción `[2]` crea una base determinística utilizando los servicios reales de StockFlow (`AuthManager`, `CatalogManager`, `InventoryManager`, `DispatchManager`, `StoreCreditManager` y `SettingsManager`):

- 3 usuarios ficticios (1 administrador y 2 vendedores).
- 4 proveedores en distintas categorías y estados.
- Productos con SKUs alfanuméricos y códigos de barras EAN-13, incluyendo productos agotados y con stock bajo.
- 2 combos de mercado con recetas válidas.
- Entradas, ajustes rápidos y salidas de inventario (efectivo, transferencia, tarjeta y crédito).
- Envíos en estados pendiente, aprobado, despachado y detenido con reintegro de stock.
- Créditos manuales y vinculados a productos (pendiente, abono parcial, liquidado con excedente a saldo a favor y cruce de saldo a favor entre créditos del mismo cliente).
- Auditoría completa (`ProductModifications` y `StoreCreditAuditLogs`).

Credenciales ficticias generadas:

| Rol | Usuario | Contraseña |
| --- | --- | --- |
| Administrador | `admin_test` | `AdminTest123!` |
| Vendedor | `vendedor_test` | `VendedorTest123!` |
| Vendedor | `cajero_test` | `CajeroTest123!` |

## 4. Crear y restaurar snapshots

- **Crear snapshot (`[5]`):** usa SQLite Online Backup API (compatible con WAL), verifica `PRAGMA integrity_check` y `PRAGMA foreign_key_check`, y guarda el respaldo en `.local/test-db/snapshots/<base>_<fecha>[_<etiqueta>].db`.
- **Restaurar snapshot (`[6]`):** bloquea la operación si la base está en uso por StockFlow, exige escribir `SI` para confirmar, mantiene el `Mutex` del directorio durante toda la restauración y revierte automáticamente ante cualquier fallo.

## 5. Pruebas manuales de migraciones

1. Use la opción `[3]` (**Crear copia de una base existente**) para importar un archivo `.db` de una versión anterior (o una copia de prueba) hacia `.local/test-db/databases/`.
2. Consulte `[8]` (**Información e integridad**) antes de abrir la app para ver la versión de esquema inicial y conteo de tablas.
3. Cree un snapshot previo con `[5]` si desea repetir la migración varias veces.
4. Inicie StockFlow con `[4]`; al arrancar ejecutará `SqliteSchemaMigrator.Migrate` exclusivamente sobre esa base de prueba.
5. Cierre StockFlow y vuelva a ejecutar `[8]` para verificar la nueva versión, `PRAGMA integrity_check = ok`, `PRAGMA foreign_key_check = 0` y la conservación de registros.

## 6. Mecanismos que protegen la base habitual

- **Flag `--data-dir` fail-closed en StockFlow:** si `--data-dir` se pasa duplicado, incompleto, relativo o inválido, StockFlow aborta el inicio con error en lugar de caer a `%LOCALAPPDATA%\StockFlow`. Sin `--data-dir`, el comportamiento habitual permanece intacto.
- **Aislamiento completo por directorio:** `tiendabodegas.db`, `-wal`/`-shm`, `logs/`, `proofs/`, `SecurityKeys` y el estado de `AuthManager` residen dentro de `.local/test-db/databases/<nombre>/`.
- **Control de concurrencia con `Mutex`:** el script y `StockFlow.TestDbCli` utilizan el mismo `Mutex` por ruta normalizada (`Local\StockFlow_{SHA256}`) que `StockFlow.exe`, impidiendo abrir dos instancias sobre la misma base o restaurar/eliminar mientras está abierta.
- **Contención de rutas:** todas las operaciones destructivas validan rutas normalizadas dentro de `.local/test-db/`, bloquean `%LOCALAPPDATA%\StockFlow` y rechazan enlaces simbólicos o junctions (`ReparsePoint`).
- **Privacidad en copias (`[3]`):** nunca se modifica la base original, no se copian `logs/` ni `proofs/` y se advierte explícitamente cuando una copia contiene usuarios o claves de seguridad.

## 7. Eliminar datos de prueba de forma segura

Use la opción `[9]` (**Eliminar base de prueba**). La herramienta verifica que la ruta esté dentro de `.local/test-db/databases/`, confirma que StockFlow no la tenga abierta, muestra la ruta absoluta y exige escribir el nombre exacto de la base antes de eliminarla con el `Mutex` adquirido.
