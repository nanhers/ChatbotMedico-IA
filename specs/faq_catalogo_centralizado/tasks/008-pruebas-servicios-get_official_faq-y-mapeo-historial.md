# Task 008 — Pruebas: `get_official_faq` + mapeo de historial

## Objetivo
Cubrir con pruebas unitarias el comportamiento crítico del nuevo flujo de FAQ, concentrándose en servicios/capa de aplicación y usando mocks para dependencias externas.

## Alcance
- Pruebas del handler `get_official_faq` (capa `ChatBot`/servicio de orquestación):
  - Caso OK: construye catálogo, persiste `role=system (official_faq_catalog)` y ejecuta reintento llamando `InterpretAndScheduleAsync(mismo AiInterpretRequestDto)`.
  - Caso FAIL: ante fallo en repositorios/join/persistencia, invoca únicamente `reply_message` con el texto EXACTO:
    - "En este momento no tengo disponible esa información. Por favor, intenta nuevamente más tarde."
    y termina sin persistir catálogo y sin reintento.
- Pruebas del mapeo de historial:
  - `role=system` se incluye en `LlmRequestDto`.

## Fuera de alcance
- Pruebas E2E/integración con WhatsApp real.

## Criterios de aceptación
- Las pruebas validan el contrato de comportamiento (OK/FAIL) de forma determinista.
- Dependencias externas (repositorios, cliente LLM, cliente de mensajería, historial) se mockean.

## Notas
- Alinear con la guía del repo: lógica de negocio en servicios/dominio, clientes externos “tontos”, repositorios CRUD básico.