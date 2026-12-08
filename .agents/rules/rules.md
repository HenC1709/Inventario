## Orquestación de Skills (Graphify + Ponytail + Anti-Slop)

1. **Descubrimiento (Graphify primero):** Antes de buscar texto con grep o abrir múltiples archivos, consulta `graphify-out/GRAPH_REPORT.md` o `graph.json` para identificar los nodos y dependencias exactas.
2. **Alcance mínimo (Ponytail manda en estructura):** Limita los cambios estrictamente a los archivos y funciones necesarios. No crees carpetas, helpers ni wrappers nuevos si la lógica cabe en lo existente.
3. **Calidad en lo modificado (Anti-Slop manda en estilo):** Dentro de las líneas que sí edites o crees, aplica criterios estrictos de anti-slop (sin comentarios obvios, sin nombres genéricos, UI limpia y semántica). Anti-slop **no** autoriza refactorizar archivos fuera del alcance definido en el paso 2.
4. **Resolución de choques:** Si Ponytail pide reutilizar un patrón viejo pero ese patrón viola Anti-Slop, corrige el patrón **solo** en el bloque que estás tocando sin reescribir todo el módulo.