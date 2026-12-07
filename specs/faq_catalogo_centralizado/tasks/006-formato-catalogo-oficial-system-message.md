# Task 006 — Formato: `official_faq_catalog` como mensaje `role=system` (XML-lite)

## Objetivo
Estandarizar el formato del mensaje `role=system` que contiene el catálogo oficial unificado para FAQ, asegurando compacidad y delimitación clara.

## Alcance
- Definir el formato final del texto a persistir como `role=system`:
  - Tag raíz: `<official_faq_catalog version="v1" generated_at="yyyy-MM-dd"> ... </official_faq_catalog>`
  - Incluir:
    - datos de `Sede` (name, address, google_maps_url)
    - datos públicos de `Medico` (todos los campos del modelo)
    - reglas de join (texto breve)
    - reglas de respuesta (p.ej. “Responde solo con esta información; si falta, usa mensaje de contingencia.”)
- Definir reglas de fecha:
  - `generated_at` se calcula en zona `America/Mexico_City`
  - `generated_at` es SOLO fecha `yyyy-MM-dd`

## Fuera de alcance
- Construcción del catálogo desde repositorios.
- Persistencia en historial.

## Criterios de aceptación
- Existe una definición única y no ambigua del payload del catálogo (estructura y campos).
- El formato permite al LLM detectar vigencia comparando `generated_at` con `currentDate_day`.

## Notas
- Este task es de especificación/contrato: su salida alimenta la implementación del handler del tool.