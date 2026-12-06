# Design — FAQ por catálogo centralizado (WhatsApp)

> **Documento de diseño (SDD)**. Este archivo es una **propuesta** para revisarse juntos.

## 1. Objetivo
Modificar **ChatbotMedico** para que el asistente pueda responder **preguntas frecuentes (FAQ)** usando información oficial, mediante un **tool-call adicional** llamado `get_official_faq` (además de `reply_message` y `schedule_appointment`) que:

**Alcance de FAQ (cerrado):** el sistema solo puede responder preguntas frecuentes sobre:
- horario
- consultorio (`descripcion_consultorio`)
- ubicación/sedes (dirección y Google Maps)
- doctora
- especialidad
- métodos de pago

Cualquier otra pregunta frecuente o tema fuera de esta lista debe responderse con el mensaje de contingencia oficial.
1) construye un **catálogo unificado** haciendo *join* entre **Sedes** y **Médicos**, y
2) **inyecta** esa información como un mensaje `role=system` identificado como `official_faq_catalog` en el **chat history**, y
3) termina ejecutando `InterpretAndScheduleAsync(mismo AiInterpretRequestDto)` para reintentar el flujo con el contexto ya hidratado.

La funcionalidad previa de `consult_catalog` para `sedes` queda absorbida por este mecanismo.

Decisión: `consult_catalog` se retira por completo (hard remove):
- Se elimina del tool registry (el LLM ya no lo verá).
- Se elimina el enrutamiento en `ExecuteToolCall`.
- Se eliminan `ConsultCatalogArgsDto`, `ICatalogToolService` y su implementación.

## 2. Estado actual (baseline)
### 2.1 Orquestación actual
- `ChatBot.InterpretAndScheduleAsync` recupera historial desde `IChatHistoryService`, lo mapea a `LlmMessageDto` (solo `user` y `model→assistant`) y construye un `LlmRequestDto` con un `system` inicial (instrucciones) + historial. [2]
- El LLM devuelve **a lo sumo 1 tool-call** y `ChatBot.ExecuteToolCall` enruta a:
  - `reply_message`
  - `schedule_appointment`
  - `consult_catalog` (deserializa `ConsultCatalogArgsDto` y delega a `ICatalogToolService`). [2]

### 2.2 Catálogo actual
- `CatalogToolService.ConsultCatalogAsync` soporta **solo** `catalogName = "sedes"` y responde con un mensaje armado a partir de `ISedesRepository.GetSingleAsync`. [1]

### 2.3 Persistencia de historial
- `ChatHistoryService.AppendAsync` agrega mensajes y recorta a `Firestore:MaxHistoryMessages`. [3]

## 3. Problema / motivación del cambio
El enfoque actual de FAQ por tool `consult_catalog` (a retirar):
- obliga al LLM a **seleccionar** explícitamente un catálogo por nombre;
- limita el crecimiento de FAQ a múltiples tools/catálogos, elevando complejidad;
- no garantiza que el LLM tenga **todo el contexto oficial** disponible cuando decide responder.

El nuevo enfoque (según el diagrama) busca:
- habilitar un tool-call `get_official_faq` para hidratar el contexto oficial **solo cuando haga falta**,
- persistir ese contexto como `role=system` (`official_faq_catalog`),
- reintentar el flujo llamando `InterpretAndScheduleAsync(mismo AiInterpretRequestDto)`.

## 4. Decisiones de arquitectura (alineadas al diagrama)
1) **Tool-call adicional**: `get_official_faq` es un tool más, al mismo nivel que `reply_message` y `schedule_appointment`.
2) **Ejecución on-demand**: el **LLM** decide si debe invocar `get_official_faq` evaluando si ya tiene un catálogo vigente para el día actual en el contexto.
   - Definición: `currentDate_day = yyyy-MM-dd(currentDate)` (derivado del `currentDate` que se inyecta en el prompt base desde `ChatBot.BuildLlmRequest`).
   - Zona horaria: la comparación de vigencia se hace en `America/Mexico_City` (misma base temporal que `currentDate`).
   - Vigencia (decidida por el LLM): el catálogo es vigente si `generated_at == currentDate_day`.
3) **Persistencia de contexto**: `get_official_faq` persiste el catálogo como mensaje `role=system` bajo el identificador lógico `official_faq_catalog` (append-only; decisión en §5.3.3).
4) **Reintento del flujo**: `get_official_faq` termina llamando `InterpretAndScheduleAsync(mismo AiInterpretRequestDto)`.
5) **Manejo de fallas del tool `get_official_faq` (catch)**: si falla cualquier paso (repositorios/join/persistencia), el backend debe **invocar únicamente** el tool `reply_message` con: "En este momento no tengo disponible esa información. Por favor, intenta nuevamente más tarde." y **terminar** el procesamiento (sin `AppendAsync` y sin reintento).

> Nota: hoy `TryMapHistoryMessageToLlmMessage` ignora roles distintos de `user` y `model`. Se requiere extenderlo para incluir `system` sin romper compatibilidad. [2]

## 5. Diseño propuesto

### 5.1 Nuevo flujo (alto nivel)
**Por cada mensaje entrante**:
1) Persistir mensaje de usuario (`role=user`) como hoy.
2) Recuperar historial y construir el request al LLM con:
   - `system` base (instrucciones actuales)
   - historial `user/assistant`
   - (si existe en historial) el catálogo `official_faq_catalog` más reciente disponible en historial (append-only).
     - La **vigencia la decide el LLM** comparando `generated_at` vs `currentDate_day` (ver §5.3.3).
3) El LLM responde con **exactamente 1 tool-call**:
   - `reply_message`, o
   - `schedule_appointment`, o
   - `get_official_faq`.
4) Si el tool-call fue `get_official_faq`, el backend:
   - construye el catálogo unificado (join Sedes×Médicos),
   - lo inyecta como mensaje `role=system` en el chat history,
   - y termina el tool ejecutando `InterpretAndScheduleAsync(mismo AiInterpretRequestDto)`.

> Nota: la condición de “cuándo” se debe invocar `get_official_faq` está definida en §4 (Ejecución on-demand), consistente con el diagrama.

**Cambio clave**: el catálogo oficial **no** se inyecta en cada mensaje. Se inyecta **on-demand** cuando el LLM detecta que es una FAQ y llama `get_official_faq`.

### 5.1.1 Diagrama de secuencia (propuesta)
```plantuml
@startuml
autonumber

actor "Usuario (WhatsApp)" as U
participant "WebhookController" as W
participant "ChatBot" as B
participant "IChatHistoryService" as H
participant "ISedesRepository" as SR
participant "IMedicosRepository" as MR
participant "ILlmClient" as L
participant "IMessageClient" as M

U -> W : Mensaje entrante (texto)
W -> B : ProcessWhatsAppWebhookAsync(rawBody)

B -> H : AppendAsync(phone, role=user, text)
B -> H : GetAsync(phone)
H --> B : conversation.messages

B -> L : GetResponseAsync(LlmRequestDto)
L --> B : toolCall (reply_message | schedule_appointment | get_official_faq)

alt reply_message
  B -> H : AppendAsync(phone, role=model, text)
  B -> M : SendTextAsync(phone, text)
else schedule_appointment
  B -> H : DeleteAsync(phone)
  B -> H : AppendAsync(phone, role=model, confirmación)
  B -> M : SendTextAsync(phone, confirmación)
else toolCall == get_official_faq
  alt tool OK
    B -> SR : Get...Async()
    B -> MR : Get...Async()
    B -> B : Join Sedes x Medicos
    B -> H : Append role=system (official_faq_catalog)
    B -> B : InterpretAndScheduleAsync(mismo AiInterpretRequestDto)
  else tool FAIL (catch)
    B -> B : reply_message(phone, "En este momento no tengo disponible esa información. Por favor, intenta nuevamente más tarde.")
  end
end

@enduml
```

### 5.2 Estrategia de inyección del catálogo

- Se define un tool **adicional** llamado `get_official_faq` (al mismo nivel que `reply_message` y `schedule_appointment`).
- El LLM lo invoca **solo** cuando detecta que el usuario hizo una pregunta FAQ **y** no tiene un catálogo `official_faq_catalog` **vigente para el día actual** en contexto.
  - Nota: el backend no “decide” vigencia; solo inyecta el catálogo disponible. La decisión de vigencia y la elección de tool-call son del LLM.
- El backend ejecuta el join Sedes×Médicos, construye el mensaje `role=system` y lo persiste en el historial.
- El tool termina ejecutando `InterpretAndScheduleAsync(mismo AiInterpretRequestDto)`.

Pros:
- Reduce tamaño de contexto en turnos no-FAQ.
- Evita pedir un turno adicional al usuario.

Contras:
- Puede implicar una segunda invocación al LLM dentro del mismo mensaje entrante (como parte del reintento interno en `InterpretAndScheduleAsync`).

### 5.3 Componentes propuestos

#### 5.3.1 Repositorios
- `ISedesRepository`
  - Estado en repo: ya existe y es **single**. Se mantiene el contrato `GetSingleAsync(ct)`. [1]
  - Cambio requerido (MVP): agregar `Id` a `SedeDto` y a la tabla `Sedes` como `INT IDENTITY`.

- `IMedicosRepository` (nuevo)
  - Decisión confirmada: se agregará un repositorio de médicos en el repo.
  - Dato confirmado: existe **un solo médico** (single).
  - Contrato propuesto (KISS): `GetSingleAsync(ct)`.
  - Persistencia SQL local (MVP): crear tabla `Medicos` con:
    - `Id INT IDENTITY` (PK)
    - `SedeId INT` (FK a `Sedes.Id`)
    - `Nombre`, `Especialidad`, `DescripcionHorario`, `MetodosPago`, `DescripcionConsultorio`
  - Implementaciones requeridas (alineado al patrón actual del repo):
    - `FirestoreMedicosRepository`
    - `SqlServerMedicosRepository`

Implicación para el “join”:
- El join Sedes×Médicos es **1:1** y se realiza por llave: `Medico.SedeId ↔ Sede.Id`.
- Se resuelve de forma determinista en memoria dentro del tool `get_official_faq`.

#### 5.3.2 Tool `get_official_faq` (nuevo tool-call del LLM)
En esta propuesta, `get_official_faq` es un **tool-call adicional** (igual que `reply_message` y `schedule_appointment`).

Responsabilidad del tool `get_official_faq` (ejecutado por backend cuando el LLM lo solicita):
- Ejecutar con manejo de errores: si falla cualquier paso (repositorios/join/persistencia), el backend debe **invocar únicamente** el tool `reply_message` con: "En este momento no tengo disponible esa información. Por favor, intenta nuevamente más tarde." y **terminar** el procesamiento (sin `AppendAsync` y sin reintento).
- Consultar datos oficiales desde:
  - `ISedesRepository`
  - `IMedicosRepository` (nuevo)
- Ejecutar el **join Sedes × Médicos** (reglas en §6).
- Formatear el resultado en un payload compacto para `role=system`.
- Persistir el mensaje `role=system` en el historial (append-only; siempre crear un nuevo `official_faq_catalog`; ver §5.3.3).
- **Reintento:** terminar el tool ejecutando `InterpretAndScheduleAsync(mismo AiInterpretRequestDto)` para que el flujo continúe como en el diagrama (el LLM ahora puede responder con `reply_message` o `schedule_appointment`).

Trade-off explícito:
- Este diseño coloca lógica de composición (join + formateo del system message) dentro de `ChatBot`/capa de aplicación. Se acepta como excepción para conservar el patrón actual del repo y porque el requerimiento pide un tool ejecutado por `ChatBot`.

#### 5.3.3 Persistencia del mensaje `role=system`
**Decisión tomada: siempre crear (append-only) `official_faq_catalog`.**
- En cada ejecución del tool `get_official_faq`, el backend **SIEMPRE crea** un nuevo mensaje `role=system` con el catálogo (`official_faq_catalog`).
- **No** se actualiza/reemplaza el mensaje anterior.
- La **fuente de verdad** para determinar si el catálogo es vigente es el atributo `generated_at`.
  - Formato: `generated_at` debe ser **solo fecha** en formato `yyyy-MM-dd`.
  - Zona horaria: `generated_at` debe calcularse en zona horaria `America/Mexico_City`.
  - Definición: `currentDate_day = yyyy-MM-dd(currentDate)`.
  - Regla de vigencia (decidida por el LLM): el catálogo es vigente si `generated_at == currentDate_day`.
  - Si **no existe** catálogo vigente para el día actual en el contexto, el LLM debe invocar `get_official_faq`.

Implicación técnica:
- **No** se requiere soporte adicional en `IChatHistoryService` para este caso; se conserva el patrón append+trim.
- Trimming y vigencia (comportamiento esperado):
  - El backend solo puede enviar al LLM los mensajes disponibles en el historial (post-trim).
  - La decisión de vigencia la toma el **LLM** con lo que reciba en contexto.
  - Si el trimming elimina el catálogo vigente del día, el LLM no lo verá y debe invocar `get_official_faq` para regenerarlo (append-only) cuando detecte una FAQ.
  - Si el LLM recibe un `official_faq_catalog` con `generated_at == currentDate_day`, debe usar `reply_message` y **no** invocar `get_official_faq`.

### 5.4 Formato del mensaje `role=system` (catálogo unificado)
El mensaje debe:
- estar claramente delimitado (p.ej. tags XML-like) para que el LLM lo use como “base de verdad”; y
- ser compacto para no exceder límites.

Ejemplo de estructura (MVP, 1 sede + 1 médico):
- `<official_faq_catalog version="v1" generated_at="yyyy-MM-dd">` (ej. `2026-12-04`, zona horaria `America/Mexico_City`)
  - `<sede name="<Sede.Name>">`
    - `name`: "<Sede.Name>"
    - `address`: "<Sede.Address>"
    - `google_maps_url`: "<Sede.GoogleMapsUrl>" 
  - `</sede>`
  - `<medico id="<Medico.Id>" sede_id="<Medico.SedeId>">`
    - `nombre`: "Dra. Geraldine Villanueva"
    - `especialidad`: "Endocrinología de Adultos"
    - `descripcion_consultorio`: "Consultorio 67, Piso 6. Acceso por la torre de consultorios"
    - `descripcion_horario`: "08:30-14:00 y 16:00-20:30 (L-V); 08:30-15:00 (Sáb)"
    - `metodos_pago`: "Efectivo, Visa, MasterCard y transferencia bancaria. Si el paciente pide, se emiten facturas."
  - `</medico>`
  - `<join_rules>`
    - "Medico.SedeId ↔ Sede.Id"
  - `</join_rules>`
  - `<response_rules>`
    - "Responde solo con esta información y solo para estas FAQ permitidas: horario, consultorio, ubicación/sedes, doctora, especialidad y métodos de pago."
    - "Si el usuario pregunta algo fuera de esa lista, o no se puede responder con estos datos, usa el mensaje de contingencia oficial."
  - `</response_rules>`
- `</official_faq_catalog>`

### 5.5 Cambios en `ChatBot`
Cambios propuestos:
1) Agregar el tool `get_official_faq` a la lista de tools disponibles del LLM (misma categoría que `reply_message` y `schedule_appointment`).
2) Extender `ExecuteToolCall` para manejar `get_official_faq`:
   - (KISS) si falla cualquier paso (repositorios/join/persistencia), responder con `reply_message` al paciente con: "En este momento no tengo disponible esa información. Por favor, intenta nuevamente más tarde.".
   - Ejecutar el tool con `try/catch`:
     - Si falla cualquier paso (repositorios/join/persistencia), el backend debe **invocar únicamente** el tool `reply_message` con: "En este momento no tengo disponible esa información. Por favor, intenta nuevamente más tarde." y terminar el procesamiento del mensaje entrante (sin `AppendAsync` y sin reintento).
   - consultar `ISedesRepository` y `IMedicosRepository`.
   - hacer el **join Sedes×Médicos**.
   - construir el `systemMessage` (catálogo unificado).
   - persistir ese `systemMessage` en el historial como `role=system` (append-only; ver §5.3.3).
   - terminar el tool ejecutando `InterpretAndScheduleAsync(mismo AiInterpretRequestDto)`.
3) Extender el mapeo del historial:
   - `TryMapHistoryMessageToLlmMessage` debe mapear `role=system` a `LlmMessageDto { Role="system" }` además de `user` y `model`. [2]

**Nota**: El diagrama implica que `ChatBot` ejecuta el join Sedes×Médicos dentro del manejo del tool `get_official_faq`. Se acepta como excepción para mantener la lógica actual del repo.

### 5.6 Cambios en `ChatHistoryService`
No se requieren cambios para soportar append-only en este caso.

Trade-off:
- Append-only es más simple y mantiene el patrón actual (append+trim).
- El trimming puede eliminar el catálogo del día; en ese caso, el comportamiento esperado es que el LLM invoque `get_official_faq` para regenerarlo cuando detecte una FAQ (ver §5.3.3).

Recomendación: mantener append-only para `official_faq_catalog` (decisión tomada; ver §5.3.3).

## 6. Reglas de join
Reglas confirmadas:
- Llave de relación (1:1): `Medico.SedeId` ↔ `Sede.Id`.
- Campos públicos del médico para FAQ: **solo** los campos del modelo de médico definidos en este documento (no incluye `Piso` ni `Acceso`).

> Nota: esto asume que el modelo/tabla de médicos contiene únicamente información pública apta para WhatsApp (sin datos sensibles).
## 7. Contratos (DTOs) propuestos
- `ChatHistoryMessageDto` ya contiene `Role` y `Text`; se reutiliza para `role=system` con el identificador lógico `official_faq_catalog`. [2][3]

> Nota: el diagrama no requiere un DTO nuevo para el catálogo; el catálogo se inyecta como texto en un mensaje `role=system`.

## 8. Consideraciones no funcionales
- **Tamaño de contexto**: limitar longitud del mensaje `system`.
  - Estrategia: incluir solo campos necesarios para FAQ.
  - Estrategia: truncar listas largas o paginar por sede.
- **Consistencia**: el catálogo debe indicar `generated_at` para auditar y para resolver cuál versión es vigente.
- **Compatibilidad de formato de fecha**:
  - `currentDate` (prompt base) mantiene su formato actual (fuente de verdad): `yyyy-MM-dd HH:mm:ss ±HH:mm` (ej. `2026-12-04 23:05:00 -06:00`).
  - Para validación de vigencia se deriva `currentDate_day = yyyy-MM-dd(currentDate)`.
  - Zona horaria: `generated_at` debe calcularse en `America/Mexico_City` (misma base temporal que `currentDate`).
  - `generated_at` debe ser `yyyy-MM-dd` para comparar de forma directa: `generated_at == currentDate_day`.
- **Seguridad/privacidad**: solo datos públicos.

## 9. Estrategia de pruebas (sin implementación)
Enfoque alineado al diagrama:
- Tests del manejo del tool `get_official_faq`:
  - construye e inserta `role=system (official_faq_catalog)`
  - ejecuta el reintento llamando `InterpretAndScheduleAsync(mismo AiInterpretRequestDto)`
  - si el tool falla (repositorios/join/persistencia), invoca únicamente `reply_message` usando exactamente: "En este momento no tengo disponible esa información. Por favor, intenta nuevamente más tarde." (sin persistir y sin reintento)
- Tests de mapeo de historial:
  - `TryMapHistoryMessageToLlmMessage` incluye mensajes `role=system`.

## 10. Migración / compatibilidad
- **Retirar `consult_catalog` (hard remove)**: la funcionalidad de ubicación/sedes queda absorbida por el flujo de FAQ con `get_official_faq`.
  - Se elimina el tool del registry/prompt.
  - Se elimina el case en `ExecuteToolCall`.
  - Se eliminan `ConsultCatalogArgsDto`, `ICatalogToolService` y su implementación.
- Ajustar el prompt base (system instructions) para eliminar referencias a `consult_catalog` y describir el uso de `get_official_faq`.

## 11. Decisiones cerradas y pendientes técnicos
1) Médicos (no existe hoy):
   - Se debe crear `IMedicosRepository` + implementaciones (Firestore/SQL) y el DTO/entidad de médico.
   - Se debe crear la **tabla local en SQL** para médicos (MVP: 1 registro).
2) Sedes (MVP):
   - Confirmado: hoy existe **1 sola sede** y se mantiene así para MVP.
   - Se conserva `ISedesRepository.GetSingleAsync(ct)` y `SedeDto` singular. [1]
3) Mensaje de contingencia oficial (guardrail KISS y tema no reconocido):
   - "Disculpa, por ahora solo puedo ayudarte a agendar, cancelar o reprogramar una cita, y responder consultas sobre horario, consultorio, ubicación/sedes, doctora, especialidad y métodos de pago. ¿En qué te puedo apoyar?" [6]
   - Regla: cualquier pregunta que no sea estrictamente sobre **horario, consultorio, ubicación/sedes, doctora, especialidad o métodos de pago** debe usar este mensaje.

---

## 12. Propuesta de próximos pasos (para revisar juntos)
- Implementar el modelo de datos (decisión cerrada):
  - Agregar `Id INT IDENTITY` a tabla `Sedes` y a `SedeDto`.
  - Crear tabla `Medicos` con: `Id INT IDENTITY`, `SedeId INT`, `Nombre`, `Especialidad`, `DescripcionHorario`, `MetodosPago`, `DescripcionConsultorio`.
  - Crear DTO/entidad de médico y `IMedicosRepository` + `SqlServerMedicosRepository` (y `FirestoreMedicosRepository` si se mantiene paridad).
- Formato final del `system` catalog (decisión cerrada): **XML-lite** con `<official_faq_catalog version="v1" generated_at="yyyy-MM-dd"> ... </official_faq_catalog>`.
- Mensajes de contingencia (decisión cerrada): se usa el **mismo** mensaje para guardrail KISS y para “info no disponible”: "Disculpa, por ahora solo puedo ayudarte a agendar, cancelar o reprogramar una cita, y responder consultas sobre horario, consultorio, ubicación/sedes, doctora, especialidad y métodos de pago. ¿En qué te puedo apoyar?".
- Actualizar spec (`.spec.md`) una vez confirmados los acuerdos.
