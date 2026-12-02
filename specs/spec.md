# ChatbotMedico — Especificación funcional (SDD)

> Documento base para iniciar Specification-Driven Development (SDD) en este repositorio.
>
> Principio: este spec describe **el comportamiento actual** del sistema en lenguaje funcional (qué hace y cómo responde), sin describir clases, capas, ni detalles de implementación.

---

## 1. Propósito

Permitir que un usuario que escribe por WhatsApp pueda:
1) solicitar una **nueva cita** con la **Dra. Geraldine Villanueva**, y
2) consultar información institucional básica de **ubicación/sedes**.

El sistema opera como un servicio web que recibe eventos (webhooks) desde WhatsApp, procesa el mensaje y envía una respuesta al usuario.

---

## 2. Alcance

### 2.1 In-Scope
- Verificación inicial del webhook (handshake) requerida por WhatsApp.
- Recepción de mensajes entrantes por webhook.
- Validación de autenticidad del webhook (firma).
- Procesamiento asíncrono del webhook (para no bloquear el ACK a WhatsApp).
- Interpretación del mensaje del usuario para:
  - pedir datos faltantes,
  - confirmar datos recolectados,
  - agendar una nueva cita,
  - responder con ubicación (sedes).
- Registro de un historial de conversación por número telefónico para dar continuidad.

---

## 3. Actores y sistemas externos

- **Usuario final**: persona que conversa por WhatsApp.
- **Proveedor WhatsApp (Meta)**: envía webhooks y recibe las respuestas.
- **Servicio de agenda (Calendario)**: registra una cita como evento.
- **Servicio de IA (LLM)**: decide la intención del usuario y la acción a ejecutar.
- **Almacenamiento de historial**: guarda conversación por teléfono.
- **Catálogo institucional**: fuente de datos para “sedes”.

---

## 4. Resumen ejecutivo (1 página): comportamiento esperado

### 4.1 Verificación del webhook (GET /webhook)
- Objetivo: permitir que WhatsApp valide que el endpoint es del sistema.
- Si el token recibido coincide con el token configurado, el sistema responde con el “challenge” solicitado.
- Si no coincide, el sistema rechaza la verificación.

**Respuestas**
- `200` con texto plano (challenge) cuando la verificación es válida.
- `403` cuando la verificación no es válida.

### 4.2 Recepción de webhook (POST /webhook)
- Objetivo: aceptar webhooks entrantes y confirmar recepción rápidamente.
- El sistema valida la firma del webhook.
- Si la firma es válida, el sistema **encola** el procesamiento para ejecutarlo de forma asíncrona.
- Si la firma no es válida, el sistema rechaza la solicitud.
- Si ocurre un error al encolar, el sistema **aun así confirma recepción** (para evitar reintentos del proveedor), dejando evidencia en logs.

**Respuestas**
- `200` cuando la firma es válida (haya o no éxito al encolar).
- `401` cuando la firma es inválida o el body no pudo leerse.

### 4.3 Procesamiento asíncrono (POST /tasks/process-webhook)
- Objetivo: procesar el webhook ya aceptado.
- El sistema decodifica el payload y valida la firma.
- Si la firma es inválida, el sistema **no reintenta** (se considera fallo lógico) y responde `200`.
- Si ocurre un error inesperado durante el procesamiento, responde `500` (para permitir reintentos del orquestador de tareas).

**Respuestas**
- `200` en procesamiento normal.
- `200` si la firma resulta inválida en esta etapa (evita reintentos infinitos).
- `400` si el payload es inválido (p. ej., no se puede decodificar).
- `500` si hay excepción no controlada durante el procesamiento.

### 4.4 Comportamiento conversacional
- Solo se procesan mensajes de texto.
- El sistema guarda cada mensaje entrante del usuario en el historial.
- El sistema consulta el historial disponible y, con base en él, decide una única acción por turno:
  1) **Responder/pedir datos** (por ejemplo, nombre o fecha/hora).
  2) **Agendar cita** (solo tras confirmación explícita del usuario).
  3) **Responder ubicación/sedes**.

### 4.5 Reglas de negocio: agendamiento
- Para agendar una cita, se requiere:
  - Nombre del paciente.
  - Fecha y hora deseadas.
  - Confirmación explícita del usuario cuando el sistema resume los datos.
- La cita se registra con duración estándar de **45 minutos**.
- Si el horario está ocupado, el sistema solicita otra opción.
- Si la fecha/hora está en el pasado, el sistema no agenda y solicita corrección.
- Tras agendar con éxito, el sistema envía confirmación y limpia el historial de conversación (best-effort).

---

## 5. Reglas funcionales (detalladas)

### 5.1 Mensajes soportados
- Solo se consideran mensajes entrantes de tipo **texto**.
- Si el webhook contiene otros tipos de mensaje, se ignoran.

### 5.2 Persistencia de historial
- El historial se asocia al número telefónico del usuario.
- Se guarda:
  - rol (usuario o sistema),
  - texto,
  - momento de registro.
- Si el historial no se puede recuperar en un turno, el sistema continúa sin historial.

### 5.3 Decisión de acción por turno
- El sistema ejecuta **una sola acción** por mensaje entrante.
- Si el proveedor de IA devuelve múltiples acciones, el sistema toma solo la primera.
- Si no se puede determinar una acción válida, el sistema responde con un mensaje genérico de incapacidad de interpretación.

### 5.4 Respuestas fuera de alcance
Si el usuario solicita algo fuera de alcance (p. ej. disponibilidad, cancelar, reprogramar, precios, atención médica), el sistema responde informando limitación y redirigiendo al flujo de “nueva cita” o “sedes”.

### 5.5 Catálogo: sedes
- Cuando el usuario pregunta por ubicación/dirección/cómo llegar/sedes, el sistema responde con:
  - nombre de la sede,
  - dirección,
  - enlace de Google Maps (directo si existe; si no, un enlace de búsqueda por dirección).
- Si no hay datos o hay error, el sistema responde con mensaje genérico de que no está disponible.

---

## 6. Contratos funcionales (HTTP)

> Nota: se describen como contratos de comportamiento (inputs/outputs) sin detallar implementación.

### 6.1 `GET /webhook` — verificación
**Entradas (query)**
- `hub.mode`
- `hub.verify_token`
- `hub.challenge`

**Salidas**
- `200 text/plain` con `hub.challenge` si la verificación es correcta.
- `403` si la verificación es incorrecta.

### 6.2 `POST /webhook` — recepción
**Entradas**
- Header `X-Hub-Signature-256` (firma)
- Body raw (JSON del webhook)

**Salidas**
- `200` si la firma es válida (aunque falle el encolado).
- `401` si la firma es inválida o el body no pudo leerse.

### 6.3 `POST /tasks/process-webhook` — procesamiento
**Entradas (JSON)**
- `rawBodyBase64`
- `signatureHeader`
- `correlationId` (opcional)

**Salidas**
- `200` si se procesó (incluye caso de firma inválida en esta etapa).
- `400` si el payload no es válido.
- `500` ante error inesperado durante procesamiento.

---

## 7. Criterios de aceptación (Gherkin)

> En este repositorio, los criterios se expresan como escenarios verificables.

### Feature: Verificación del webhook

Scenario: WEBHOOK-GET-001 Verificación exitosa

Given el token de verificación del sistema está configurado

When WhatsApp invoca GET /webhook con mode="subscribe" y verify_token correcto

Then el sistema responde 200

And el body contiene el challenge en texto plano

----------------------------------------

Scenario: WEBHOOK-GET-002 Verificación rechazada

When WhatsApp invoca GET /webhook con token incorrecto

Then el sistema responde 403

----------------------------------------

### Feature: Recepción de webhook

Scenario: WEBHOOK-POST-001 Firma inválida

Given un webhook con firma inválida

When se invoca POST /webhook

Then el sistema responde 401

----------------------------------------

Scenario: WEBHOOK-POST-002 Firma válida y encolado

Given un webhook con firma válida

When se invoca POST /webhook

Then el sistema responde 200

And el sistema agenda el procesamiento asíncrono

----------------------------------------

Scenario: WEBHOOK-POST-003 Firma válida pero falla el encolado

Given un webhook con firma válida

And ocurre un error al agendar el procesamiento asíncrono

When se invoca POST /webhook

Then el sistema responde 200

----------------------------------------

### Feature: Procesamiento asíncrono

Scenario: TASKS-001 Payload inválido

Given un request a POST /tasks/process-webhook con rawBodyBase64 inválido

Then el sistema responde 400

----------------------------------------

Scenario: TASKS-002 Firma inválida en worker

Given un request válido a POST /tasks/process-webhook

And la firma no corresponde al body

Then el sistema responde 200

----------------------------------------

Scenario: TASKS-003 Error inesperado

Given un request válido a POST /tasks/process-webhook

When ocurre un error inesperado durante el procesamiento

Then el sistema responde 500

----------------------------------------

### Feature: Conversación — solicitar datos y agendar

Scenario: CHAT-001 Falta nombre

Given el usuario pide agendar cita sin proporcionar nombre

When el sistema procesa el mensaje

Then el sistema solicita el nombre del paciente

----------------------------------------

Scenario: CHAT-002 Falta fecha/hora

Given el usuario proporciona nombre pero no fecha/hora

When el sistema procesa el mensaje

Then el sistema solicita fecha y hora deseadas

----------------------------------------

Scenario: CHAT-003 Confirmación obligatoria antes de agendar

Given el usuario ya proporcionó nombre y fecha/hora

When el sistema procesa el mensaje

Then el sistema responde con un resumen de los datos

And solicita confirmación explícita

----------------------------------------

Scenario: CHAT-004 Conflicto de agenda

Given el usuario confirma un horario

And el horario ya está ocupado

When el sistema intenta registrar la cita

Then el sistema solicita otra fecha u hora

----------------------------------------

Scenario: CHAT-005 Cita agendada

Given el usuario confirmó explícitamente los datos

And el horario está disponible

When el sistema registra la cita

Then el sistema envía una confirmación con fecha y hora

----------------------------------------

### Feature: Catálogo — sedes


Scenario: CAT-SEDES-001 Consulta de ubicación

Given el usuario pregunta por dirección o cómo llegar

When el sistema procesa el mensaje

Then el sistema responde con la sede y un enlace de Google Maps

----------------------------------------

---

## 8. Notas de operación (estado actual)

- El sistema prioriza **evitar reintentos** del proveedor de WhatsApp cuando el webhook ya fue recibido (ACK 200 incluso si falla el encolado).
- En el procesamiento asíncrono, una firma inválida se trata como fallo lógico y se responde 200 para evitar reintentos infinitos.

