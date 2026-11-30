-- ============================================================================
-- 25/11/2026 — Distinguir CI de NIT en el cliente.
--
-- Hasta ahora ci_nit era un campo libre: no se sabia si el numero era una
-- cedula de identidad o un NIT, y por eso no se podia controlar su formato.
-- Se agrega tipo_documento y se deduce el valor de los clientes ya cargados:
-- NIT si tienen razon social (son empresas) o si el numero tiene 10 digitos
-- o mas, que es lo tipico de un NIT; CI en el resto.
--
-- El formato en si (cantidad de digitos) lo valida la aplicacion, no un CHECK,
-- para no rechazar datos viejos que se cargaron sin control.
--
-- Es idempotente: se puede correr varias veces sin romper nada.
-- ============================================================================

BEGIN;

ALTER TABLE clientes
    ADD COLUMN IF NOT EXISTS tipo_documento VARCHAR(10) NOT NULL DEFAULT 'CI';

-- DNI entra para los clientes de Argentina: Bermejo es frontera y un cliente
-- argentino no tiene cedula boliviana. Se vuelve a crear el CHECK por si la
-- migracion ya se habia corrido con la lista anterior.
ALTER TABLE clientes DROP CONSTRAINT IF EXISTS clientes_tipo_documento_check;
ALTER TABLE clientes
    ADD CONSTRAINT clientes_tipo_documento_check
    CHECK (tipo_documento IN ('CI','NIT','DNI'));

-- Solo la primera vez: despues, el tipo lo elige quien carga el cliente.
UPDATE clientes
   SET tipo_documento = 'NIT'
 WHERE tipo_documento = 'CI'
   AND (razon_social IS NOT NULL
        OR length(regexp_replace(ci_nit, '\D', '', 'g')) >= 10);

COMMIT;

-- Comprobacion
SELECT tipo_documento, count(*) AS clientes
  FROM clientes
 GROUP BY tipo_documento
 ORDER BY 1;
