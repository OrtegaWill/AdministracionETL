# 12. Manual de usuario

> Versión 1.0. Describe las pantallas tal como quedaron al cerrar la Fase 6. La app administra el esquema `control` de PostgreSQL; no ejecuta el ETL, solo lo configura y muestra lo que el motor registró.

## Antes de empezar

- **Operador.** La primera vez la app pide "Nombre del operador". No es un login (no hay autenticación, decisión de Will): es el nombre que queda en la bitácora `logs/auditoria-AAAAMMDD.log` junto con la IP. Se cambia con el botón de la esquina superior derecha.
- **Base de datos.** El pie del menú muestra a qué servidor y base está conectada la app. Si no hay conexión, ve a **Ajustes**.
- **Credenciales.** Contraseñas y propiedades sensibles se muestran y guardan en texto plano (decisión de Will). Usa la app solo en la red interna.
- **Varios administradores.** Si alguien guardó el mismo registro antes que tú, la app avisa con "otro administrador lo modificó" y no sobrescribe. Recarga y repite el cambio.

## Menú

| Sección | Para qué sirve |
|---|---|
| Dashboard | Conteos de catálogos, configuraciones por estado de diagnóstico, corridas de hoy y de 7 días, errores, notificaciones y bloqueos recientes. |
| Catálogos → Conexiones, Propiedades | Orígenes y destinos (`etl_conexion`) y sus parámetros clave-valor. La ficha de la conexión indica qué propiedades faltan según su tipo. |
| Catálogos → Procesos, Correos | Pipelines (`etl_proceso`) y sus destinatarios TO/CC/BCC. |
| Configuración ETL → Configuraciones, Procedimientos | Cada tarea de extracción o transformación y los procedimientos que corren después de ella. |
| Configuración ETL → Exploración ETL | Ejecuta y ajusta la consulta de una configuración sobre su conexión, diagnostica la conexión y muestra tablas y DDL. |
| Asistente ETL | Crea un flujo completo en 8 pasos, reutilizando lo que ya existe. |
| Replicación inteligente | Copia una conexión, proceso o configuración como plantilla. |
| Diagnóstico | Lista qué configuraciones, procesos y conexiones no son funcionales y por qué. |
| Flujos gráficos | Diagrama de dependencias de un proceso o de una conexión, y mapa de conexiones compartidas. |
| Comparador | Diferencias campo a campo entre dos registros del mismo tipo. |
| Monitoreo | Corridas, detalles, errores, checkpoints, notificaciones y bloqueos que escribió el motor. |
| Ajustes | Conexión a la BD, reglas por tipo de conexión y bitácora. |

## Catálogos y configuración

1. Las listas tienen búsqueda, orden y paginación. Haz clic en una fila para abrir su ficha.
2. En la ficha, edita y pulsa **Guardar**. Los selectores (conexión, proceso) buscan por clave o nombre.
3. **Desactivar** deja el registro sin borrarlo: el motor deja de usarlo. Es lo recomendado.
4. **Eliminar** muestra antes el impacto:
   - Si el registro tiene historial de ejecuciones o lo usan otras configuraciones, el borrado se bloquea y la app explica por qué.
   - Si tiene hijos que se borran en cascada (propiedades, procedimientos), los lista y pide confirmarlo.
5. El panel **Diagnóstico** de cada ficha dice si el registro es funcional, no solo válido para la BD. Cada hallazgo explica la causa, propone alternativas y, cuando aplica, trae un botón **Solucionar** que lleva a la pantalla correcta.

### Pestañas de una configuración

- **Configuración**: el formulario completo. Los campos dependen del tipo de tarea y del tipo de carga.
- **Procedimientos**: alta, edición, activar o desactivar y orden de los procedimientos posteriores. Los parámetros son un objeto JSON.
- **Historial**: cuántas veces corrió, cuántas terminaron bien o con error, la última corrida, la duración media, las últimas ejecuciones y sus checkpoints. Cada ejecución abre su trazabilidad.

## Asistente ETL

Pasos: Proceso → Correos → Origen → Destino → Entidad → Procedimientos → Validar → Confirmar.

- En cada paso eliges **usar uno existente** o **crear uno nuevo**. Si eliges uno existente, el asistente muestra su diagnóstico y solo pide lo que le falta. Por ejemplo, una propiedad requerida se agrega sin duplicar la conexión.
- El destino puede ser la misma conexión que el origen.
- El servidor valida el borrador mientras escribes. **Validar** muestra todo lo que se creará y los hallazgos pendientes.
- Nada se guarda hasta **Confirmar**. Se guarda todo en una sola transacción: si algo falla, no queda nada a medias.
- El borrador se conserva en el navegador si cierras la pestaña. **Cancelar y descartar el borrador** lo borra.

## Replicación inteligente

1. Elige el tipo (conexión, proceso o configuración) y el registro original. También se llega desde el botón **Replicar** de cada ficha.
2. Elige el alcance: solo el registro o el registro con sus dependientes. Para una configuración, elige también el proceso destino.
3. **Generar plan y comparar** arma el plan:
   - Los campos únicos (claves) quedan para que los cambies.
   - Los datos sensibles no se copian.
   - Las conexiones y procesos que ya existen se reutilizan en lugar de duplicarse.
4. Revisa el comparador original contra copia y los hallazgos. Si el plan no es funcional, la app lo dice antes de guardar.
5. **Confirmar replicación** guarda en una transacción. Las réplicas nacen inactivas, salvo que indiques lo contrario.

## Flujos gráficos y Comparador

- **Flujos**:
  - *Proceso* dibuja proceso → configuraciones → conexiones de origen y destino → procedimientos, con el color del diagnóstico en cada nodo. Un nodo rojo "Procedimiento faltante" aparece cuando la configuración pide ejecutar un procedimiento y no tiene ninguno activo.
  - *Conexión* muestra quién la usa.
  - *Mapa* muestra las conexiones compartidas entre procesos.
  - Clic en un nodo abre su ficha.
- **Comparador**: elige dos registros del mismo tipo. Muestra los campos iguales y diferentes, y los hijos emparejados por llave natural, como el nombre de una propiedad o el orden de un procedimiento.

## Monitoreo y trazabilidad

Las tablas operativas las escribe el motor ETL. La app solo las lee; la única excepción es el checkpoint (ver abajo).

1. **Filtros**: proceso, estado, desde y hasta (el día de "hasta" no se incluye) y UUID de la corrida. Se aplican a las seis pestañas y se conservan mientras la pestaña del navegador siga abierta. **Limpiar filtros** los quita.
2. Cada pestaña indica cuántos registros hay. **Ejecuciones** muestra además cuántos detalles y errores tuvo cada corrida.
3. Haz clic en una ejecución, o en un detalle o error, para abrir su **trazabilidad**:
   - Cabecera: estado, UUID, inicio, fin, duración, usuario y host.
   - Una tarjeta por configuración ejecutada, con sus contadores (leídos, insertados, actualizados, sin cambios, omitidos, con error) y los errores de ese paso, incluido el detalle técnico.
   - Los checkpoints, notificaciones y bloqueos de esa corrida.
   - Enlaces a la configuración y al flujo del proceso.
4. **Editar un checkpoint** (decisión D5): en la pestaña Checkpoints, haz clic en el checkpoint. Solo se puede editar el más reciente de cada configuración.
   - Escribe el nuevo `valor_delta`, confirma escribiendo la clave de la entidad y vuelve a confirmar.
   - El cambio queda en la bitácora con el valor anterior y el nuevo.
   - No se pueden crear checkpoints nuevos, porque la tabla exige una ejecución real.

## Exploración ETL

1. Abre una configuración y pulsa **Explorar** (o elige la configuración en **Configuración ETL → Exploración ETL**).
2. La pantalla prueba la conexión origen. Si falla, muestra el motivo (por ejemplo "Usuario o contraseña incorrectos" o "Faltan: database, user") y el botón **Revisar y actualizar parámetros**. Al guardar el formulario vuelve a probar sola.
3. El editor trae la `query_origen` guardada, o una sugerida si está vacía. Si tiene parámetros como `:LAST_DELTA`, aparece un campo para cada uno (`:LAST_DELTA` viene con el último checkpoint).
4. **Ejecutar** (o Ctrl+Enter) muestra hasta 200 filas (ajustable). Solo se permiten consultas de lectura y nunca se guarda nada en esa base.
5. **Guardar en etl_configuracion** escribe la consulta del editor en `query_origen`. Si no la ejecutaste con éxito antes, la app lo advierte.
6. A la izquierda, elige esquema y tabla para ver su **DDL** y sus columnas. El icono de lápiz escribe un `SELECT` de esa tabla en el editor.
7. Con **Destino** se exploran las tablas de la conexión destino (sin guardar consulta). Desde **Conexiones → Explorar** se puede explorar cualquier conexión PostgreSQL, SQL Server u Oracle.

## Ajustes

- **Conexión a la base de datos**:
  - **Probar conexión** revisa que existan las 12 tablas del esquema `control`, sus triggers y el permiso de escritura, sin guardar nada.
  - **Guardar y aplicar** solo se habilita si la prueba pasó. Se aplica sin reiniciar la app.
- **Reglas por tipo de conexión**:
  - Define qué propiedades son requeridas u opcionales para cada tipo. Se guardan en `config/reglas-tipo-conexion.json`.
  - **Proponer reglas desde los datos** sugiere reglas a partir de las conexiones que ya existen.
  - Las reglas marcadas `PROPUESTA` generan advertencias, no errores.
- **Bitácora**: consulta el log de operaciones (quién, cuándo, desde qué IP, qué cambió y con qué resultado), filtrando por fechas, operador o acción.

## Mensajes frecuentes

| Mensaje | Qué hacer |
|---|---|
| Otro administrador modificó el registro | Recarga y repite el cambio. |
| Ya existe un registro con esa clave | Cambia la clave; las claves de proceso, conexión y entidad son únicas. |
| No se puede eliminar: tiene historial o dependencias | Desactívalo en lugar de borrarlo. |
| La base de datos no está disponible | Revisa **Ajustes → Conexión a la base de datos**. |
| Exploración: "Error de conexión" o "Parámetros de conexión" | Pulsa **Revisar y actualizar parámetros**; la app vuelve a probar al guardar. |
| Exploración: "La exploración solo permite consultas de lectura" | Usa `SELECT`/`WITH`. Los cambios en las BD los hace el motor ETL. |
| El plan no es funcional | Revisa los hallazgos en rojo del plan antes de crear la copia o confirmar el asistente. |
