#!/bin/bash
# ═══════════════════════════════════════════════════════════════════════════
# RabbitMQ Bootstrap  (rabbitmq_setup.sh)
#
# Run AFTER the RabbitMQ container is healthy.
# docker-compose calls this via a "setup" service that depends_on rabbitmq.
#
# Creates:
#   - vhost:      paymesh
#   - user:       paymesh  (password from env)
#   - exchange:   paymesh.events  (topic, durable)
#   - queues:     paymesh.payments | settlements | reversals | reconciliation
#   - DLX:        paymesh.dlx  (topic, durable)
#   - DLQ:        paymesh.dlq  (durable)
#   - bindings:   each queue ← exchange on its routing key pattern
# ═══════════════════════════════════════════════════════════════════════════

set -e

RABBITMQ_HOST="${RABBITMQ_HOST:-localhost}"
RABBITMQ_PORT="${RABBITMQ_PORT:-15672}"
RABBITMQ_USER="${RABBITMQ_USER:-guest}"
RABBITMQ_PASS="${RABBITMQ_PASS:-guest}"
APP_USER="paymesh"
APP_PASS="${RABBITMQ_APP_PASSWORD:-paymesh_dev}"
VHOST="paymesh"

BASE_URL="http://${RABBITMQ_HOST}:${RABBITMQ_PORT}/api"
AUTH="${RABBITMQ_USER}:${RABBITMQ_PASS}"

echo "═══ PayMesh RabbitMQ Setup ═══"
echo "    Broker: ${RABBITMQ_HOST}:${RABBITMQ_PORT}"
echo "    VHost:  ${VHOST}"
echo ""

# Helper
api() {
  curl -s -f -u "$AUTH" -H "Content-Type: application/json" "$BASE_URL$1" "${@:2}"
}

# ── 1. Create vhost
echo "[1/7] Creating vhost '${VHOST}' …"
api "/vhosts/${VHOST}" -X PUT -d '{}' || true

# ── 2. Create application user
echo "[2/7] Creating user '${APP_USER}' …"
api "/users/${APP_USER}" -X PUT -d "{\"password\":\"${APP_PASS}\",\"tags\":\"\"}" || true

# ── 3. Grant permissions
echo "[3/7] Granting permissions …"
api "/permissions/${VHOST}/${APP_USER}" -X PUT \
  -d '{"configure":".*","write":".*","read":".*"}' || true

# ── 4. Declare the main topic exchange
echo "[4/7] Declaring exchange 'paymesh.events' …"
api "/exchanges/${VHOST}/paymesh.events" -X PUT \
  -d '{"type":"topic","durable":true,"auto_delete":false,"arguments":{}}'

# ── 5. Declare the Dead-Letter exchange
echo "[5/7] Declaring DLX 'paymesh.dlx' …"
api "/exchanges/${VHOST}/paymesh.dlx" -X PUT \
  -d '{"type":"topic","durable":true,"auto_delete":false,"arguments":{}}'

# ── 6. Declare queues (each with x-dead-letter-exchange pointing to DLX)
echo "[6/7] Declaring queues …"

declare_queue() {
  local QNAME="$1"
  local DLQ_KEY="$2"
  api "/queues/${VHOST}/${QNAME}" -X PUT \
    -d "{\"durable\":true,\"auto_delete\":false,\"arguments\":{\"x-dead-letter-exchange\":\"paymesh.dlx\",\"x-dead-letter-routing-key\":\"${DLQ_KEY}\"}}"
  echo "    ✓ ${QNAME}"
}

declare_queue "paymesh.payments"        "dlq.paymesh.payments"
declare_queue "paymesh.settlements"     "dlq.paymesh.settlements"
declare_queue "paymesh.reversals"       "dlq.paymesh.reversals"
declare_queue "paymesh.reconciliation"  "dlq.paymesh.reconciliation"

# DLQ itself (no DLX — terminal queue)
api "/queues/${VHOST}/paymesh.dlq" -X PUT \
  -d '{"durable":true,"auto_delete":false,"arguments":{}}'
echo "    ✓ paymesh.dlq"

# ── 7. Bind queues to the exchange on their routing keys
echo "[7/7] Creating bindings …"

bind() {
  local QUEUE="$1"
  local KEY="$2"
  api "/bindings/${VHOST}/e/paymesh.events/q/${QUEUE}" -X POST \
    -d "{\"routing_key\":\"${KEY}\",\"arguments\":{}}"
  echo "    ✓ paymesh.events → ${QUEUE}  (key: ${KEY})"
}

bind "paymesh.payments"        "paymesh.payment.*"
bind "paymesh.settlements"     "paymesh.settlement.*"
bind "paymesh.reversals"       "paymesh.reversal.*"
bind "paymesh.reconciliation"  "paymesh.reconciliation.*"

# Bind DLQ to DLX with wildcard
api "/bindings/${VHOST}/e/paymesh.dlx/q/paymesh.dlq" -X POST \
  -d '{"routing_key":"dlq.#","arguments":{}}'
echo "    ✓ paymesh.dlx → paymesh.dlq  (key: dlq.#)"

echo ""
echo "═══ RabbitMQ setup complete ═══"
