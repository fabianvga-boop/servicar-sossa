-- ============================================================================
-- 26/11/2026 — Pais de la placa del vehiculo.
--
-- La placa era texto libre y entraba cualquier cosa. Bermejo es frontera, asi
-- que al taller llegan vehiculos con placa boliviana (4 numeros y 3 letras,
-- 1234ABC, o las antiguas de 3 numeros) y con placa argentina (AB123CD del
-- Mercosur, ABC123 anterior a 2016, y los formatos de moto A123BCD y 123BCD).
-- Guardar el pais permite exigir el formato correcto y dibujar la placa con el
-- marco que le corresponde.
--
-- El formato en si lo valida la aplicacion, no un CHECK, para no rechazar
-- placas viejas que se cargaron sin control.
--
-- Es idempotente: se puede correr varias veces sin romper nada.
-- ============================================================================

BEGIN;

ALTER TABLE vehiculos
    ADD COLUMN IF NOT EXISTS pais_placa VARCHAR(12) NOT NULL DEFAULT 'Bolivia';

ALTER TABLE vehiculos DROP CONSTRAINT IF EXISTS vehiculos_pais_placa_check;
ALTER TABLE vehiculos
    ADD CONSTRAINT vehiculos_pais_placa_check
    CHECK (pais_placa IN ('Bolivia','Argentina'));

-- Solo la primera vez: lo que no tenga forma de placa boliviana y si de
-- argentina se marca como tal. El resto queda en Bolivia, que es lo habitual.
UPDATE vehiculos
   SET pais_placa = 'Argentina'
 WHERE pais_placa = 'Bolivia'
   AND upper(placa) !~ '^[0-9]{3,4}[A-Z]{3}$'
   AND upper(placa) ~ '^([A-Z]{2}[0-9]{3}[A-Z]{2}|[A-Z]{3}[0-9]{3}|[A-Z][0-9]{3}[A-Z]{3})$';

COMMIT;

-- Comprobacion
SELECT pais_placa, count(*) AS vehiculos
  FROM vehiculos
 GROUP BY pais_placa
 ORDER BY 1;
