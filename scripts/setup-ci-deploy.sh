#!/usr/bin/env bash
#
# floQ — Einmal-Setup: Deploy über GitHub Actions
#
# Danach deployt jeder Push auf main automatisch nach floq.at
# (Job „Deploy floq.at“ in .github/workflows/ci.yml, nach Build & Test).
#
# Was das Script macht:
#   1) Erzeugt einen eigenen Deploy-Schlüssel (~/.ssh/floq_deploy), falls nicht vorhanden.
#   2) Hinterlegt den Public Key am Server — beschränkt per forced command:
#      der Schlüssel kann NUR den Deploy ausführen (kein Shell, kein Forwarding).
#   3) Setzt die GitHub-Secrets FLOQ_DEPLOY_KEY und FLOQ_KNOWN_HOSTS (per gh CLI).
#
# Voraussetzungen: dein normaler SSH-Zugang auf den Server, gh CLI eingeloggt
# (`brew install gh && gh auth login`).
#
# Idempotent — kann gefahrlos mehrfach laufen.
#
set -euo pipefail

SERVER_HOST="root@46.62.224.113"
SERVER_IP="46.62.224.113"
SERVER_PATH="/opt/floq"
COMPOSE_FILE="compose.production.yaml"
REPO="da-herbst/floQ"
KEY_FILE="${HOME}/.ssh/floq_deploy"

BOLD=$'\033[1m'; GREEN=$'\033[32m'; RED=$'\033[31m'; CYAN=$'\033[36m'; RESET=$'\033[0m'
step() { echo "${BOLD}${CYAN}▶ $*${RESET}"; }
ok()   { echo "${GREEN}✓ $*${RESET}"; }
fail() { echo "${RED}✗ $*${RESET}" >&2; exit 1; }

command -v gh >/dev/null || fail "gh CLI fehlt — brew install gh && gh auth login"
gh auth status >/dev/null 2>&1 || fail "gh nicht eingeloggt — gh auth login"

# --- 1) Schlüssel ---------------------------------------------------------
step "Deploy-Schlüssel"
if [ ! -f "${KEY_FILE}" ]; then
  ssh-keygen -q -t ed25519 -N "" -C "floq-ci-deploy" -f "${KEY_FILE}"
  ok "neu erzeugt: ${KEY_FILE}"
else
  ok "vorhanden: ${KEY_FILE}"
fi
PUB_KEY="$(cat "${KEY_FILE}.pub")"

# --- 2) Server: Public Key mit forced command ------------------------------
# flock serialisiert gegen parallele Deploys (z. B. scripts/deploy.sh aus Rider).
step "Server: Schlüssel hinterlegen (nur Deploy erlaubt)"
DEPLOY_CMD="flock /tmp/floq-deploy.lock sh -c 'cd ${SERVER_PATH} && git pull --ff-only && docker compose -f ${COMPOSE_FILE} up -d --build'"
AUTH_LINE="restrict,command=\"${DEPLOY_CMD}\" ${PUB_KEY}"

# Alte floq-ci-deploy-Zeilen ersetzen, damit Änderungen am Befehl greifen.
printf '%s\n' "${AUTH_LINE}" | ssh "${SERVER_HOST}" '
  set -e
  umask 077
  mkdir -p ~/.ssh
  touch ~/.ssh/authorized_keys
  line="$(cat)"
  # grep: 1 = keine Zeile uebrig (ok), >1 = echter Fehler -> Original unangetastet lassen.
  grep -v "floq-ci-deploy$" ~/.ssh/authorized_keys > ~/.ssh/authorized_keys.tmp || [ $? -eq 1 ]
  printf "%s\n" "$line" >> ~/.ssh/authorized_keys.tmp
  mv ~/.ssh/authorized_keys.tmp ~/.ssh/authorized_keys
'
ok "authorized_keys aktualisiert"

# --- 3) GitHub-Secrets -----------------------------------------------------
step "GitHub-Secrets setzen (${REPO})"
KNOWN_HOSTS="$(ssh-keygen -F "${SERVER_IP}" 2>/dev/null | grep -v '^#' || true)"
if [ -z "${KNOWN_HOSTS}" ]; then
  fail "Host-Key von ${SERVER_IP} nicht in ~/.ssh/known_hosts — einmal 'ssh ${SERVER_HOST} true' ausführen und Fingerprint prüfen."
fi
gh secret set FLOQ_DEPLOY_KEY  --repo "${REPO}" < "${KEY_FILE}"
printf '%s\n' "${KNOWN_HOSTS}" | gh secret set FLOQ_KNOWN_HOSTS --repo "${REPO}"
ok "FLOQ_DEPLOY_KEY und FLOQ_KNOWN_HOSTS gesetzt"

echo
echo "${BOLD}${GREEN}✓ Fertig.${RESET} Ab jetzt deployt jeder Push auf main automatisch nach floq.at."
echo "  Erster Deploy jetzt: gh workflow run CI --repo ${REPO} --ref main"
echo
