#!/usr/bin/env bash
set -euo pipefail

compose=(docker compose --env-file .env.example -f compose.yaml -f compose.ci.yaml)
python_image=python:3.12-alpine@sha256:cacea6413405af7efdaae645a67f890109dc8a3b5f138162491a2e56e87306a8
tls_dir="$(mktemp -d)"
proxy="${COMPOSE_PROJECT_NAME:?Set a dedicated smoke-test project}-nginx"
cleanup() {
    if docker container inspect "$proxy" >/dev/null 2>&1; then
        docker rm -f "$proxy" >/dev/null
    fi
    rm -f "$tls_dir"/{root,intermediate,cert,web,key,wrong,unreadable}.pem "$tls_dir"/{root,intermediate}.key \
        "$tls_dir"/{intermediate,web}.csr "$tls_dir"/{ca,leaf}.ext "$tls_dir"/startup-error.log "$tls_dir"/cookies
    rmdir "$tls_dir"
}
trap cleanup EXIT

openssl req -x509 -newkey rsa:2048 -nodes -days 1 \
    -keyout "$tls_dir/root.key" -out "$tls_dir/root.pem" -subj "/CN=CertSight CI root"
openssl req -new -newkey rsa:2048 -nodes \
    -keyout "$tls_dir/intermediate.key" -out "$tls_dir/intermediate.csr" -subj "/CN=CertSight CI intermediate"
printf '%s\n' 'basicConstraints=critical,CA:TRUE,pathlen:0' 'keyUsage=critical,keyCertSign,cRLSign' > "$tls_dir/ca.ext"
openssl x509 -req -days 1 -in "$tls_dir/intermediate.csr" \
    -CA "$tls_dir/root.pem" -CAkey "$tls_dir/root.key" -set_serial 1 -extfile "$tls_dir/ca.ext" -out "$tls_dir/intermediate.pem"
openssl req -new -newkey rsa:2048 -nodes \
    -keyout "$tls_dir/key.pem" -out "$tls_dir/web.csr" -subj "/CN=certsight-ci.local"
printf '%s\n' 'subjectAltName=DNS:certsight-ci.local,DNS:certsight-web' 'extendedKeyUsage=serverAuth' > "$tls_dir/leaf.ext"
openssl x509 -req -days 1 -in "$tls_dir/web.csr" \
    -CA "$tls_dir/intermediate.pem" -CAkey "$tls_dir/intermediate.key" -set_serial 2 -extfile "$tls_dir/leaf.ext" -out "$tls_dir/web.pem"
cat "$tls_dir/web.pem" "$tls_dir/intermediate.pem" > "$tls_dir/cert.pem"
sudo chown 1654 "$tls_dir/key.pem"
sudo chmod 600 "$tls_dir/key.pem"

docker network create "$CERTSIGHT_PROXY_NETWORK"
# Only the isolated proxy network is trusted, not other Compose networks.
export ForwardedHeaders__KnownNetworks__0
ForwardedHeaders__KnownNetworks__0="$(docker network inspect "$CERTSIGHT_PROXY_NETWORK" --format '{{(index .IPAM.Config 0).Subnet}}')"
"${compose[@]}" up -d --wait --wait-timeout 180

docker run -d --name "$proxy" --network "$CERTSIGHT_PROXY_NETWORK" --network-alias certsight-ci.local \
    -v "$tls_dir:/tls:ro" -v "$PWD/.github/scripts/compose-smoke-nginx.conf:/etc/nginx/conf.d/default.conf:ro" \
    nginx:1.28-alpine@sha256:a8b39bd9cf0f83869a2162827a0caf6137ddf759d50a171451b335cecc87d236
probe_proxy() {
    docker run --rm --network "$CERTSIGHT_PROXY_NETWORK" -e "CERTSIGHT_VERIFY_RESTORE=$1" \
        -v "$tls_dir/root.pem:/tls/root.pem:ro" -v "$PWD/.github/scripts/compose-smoke-test.py:/smoke.py:ro" \
        -v "$tls_dir/cookies:/cookies:rw" \
        "$python_image" python /smoke.py
}
install -m 600 /dev/null "$tls_dir/cookies"
probe_proxy false

read_protected_password() {
    "$@" exec -T db psql -U certsight -d certsight -Atc \
        "SELECT \"ProtectedPassword\" FROM \"SmtpSettings\" WHERE \"Username\" = 'compose-smoke'"
}
protected="$(read_protected_password "${compose[@]}")"
test -n "$protected"
test "$protected" != 'Compose-Smoke-SMTP-Password'
assert_protected_password() {
    if [ "$(read_protected_password "$@")" != "$protected" ]; then
        echo "The protected SMTP password did not survive the operation." >&2
        return 1
    fi
}

"${compose[@]}" up -d --wait --wait-timeout 180

# Verify a dump and key-ring archive before testing the direct TLS mode.
backup_dir="$(mktemp -d)"
restore_project="${COMPOSE_PROJECT_NAME}-restore"
restore=("${compose[@]}" --project-name "$restore_project")
cleanup_restore() {
    if [ "$?" -ne 0 ]; then
        "${restore[@]}" logs --no-color --tail 100 db migrate web worker >&2
    fi
    "${restore[@]}" down --volumes
    rm -f "$backup_dir/db.dump" "$backup_dir/keys.tar.gz" "$backup_dir/postgres-password"
    rmdir "$backup_dir"
    cleanup
}
trap cleanup_restore EXIT
umask 077
"${compose[@]}" exec -T db sh -c 'pg_dump -Fc -U "$POSTGRES_USER" "$POSTGRES_DB"' > "$backup_dir/db.dump"
"${compose[@]}" run --no-deps --rm -T --entrypoint tar web -czf - -C /var/lib/certsight/keys . > "$backup_dir/keys.tar.gz"
tar -tzf "$backup_dir/keys.tar.gz" | grep -E '^\./key-[^/]+\.xml$' >/dev/null
if [ -n "${CERTSIGHT_SMOKE_UPGRADE_TAG:-}" ]; then
    CERTSIGHT_CI_TAG="$CERTSIGHT_SMOKE_UPGRADE_TAG" "${compose[@]}" up -d --wait --wait-timeout 180
    docker restart "$proxy" >/dev/null
    probe_proxy true
    assert_protected_password "${compose[@]}"
    echo "Compose upgrade to $CERTSIGHT_SMOKE_UPGRADE_TAG passed."
fi

read_heartbeat() {
    "${compose[@]}" exec -T db psql -U certsight -d certsight -AtF : -c \
        "SELECT \"LastSeenAt\", \"IsBusy\" FROM \"WorkerHeartbeats\" WHERE \"Name\" = 'monitoring'"
}
before_stop="$(read_heartbeat)"
"${compose[@]}" stop web worker
after_stop="$(read_heartbeat)"
if [ -z "$before_stop" ] || [[ "$after_stop" != *:f || "$after_stop" == "$before_stop" ]]; then
    echo "The Worker did not write its final idle heartbeat." >&2
    exit 1
fi
test "$(docker inspect --format '{{.State.ExitCode}}' "$("${compose[@]}" ps -aq worker)")" = 0
echo "Graceful Worker shutdown passed."

"${restore[@]}" up -d --wait db
"${restore[@]}" exec -T db sh -c 'pg_restore --exit-on-error --single-transaction --no-owner -U "$POSTGRES_USER" -d "$POSTGRES_DB"' \
    < "$backup_dir/db.dump"
"${restore[@]}" run --no-deps --rm -T --entrypoint tar web -xzf - -C /var/lib/certsight/keys < "$backup_dir/keys.tar.gz"
"${restore[@]}" up -d --wait --wait-timeout 180
# Re-resolve the alias after switching projects.
docker restart "$proxy" >/dev/null
probe_proxy true
assert_protected_password "${restore[@]}"

# Rotate the password and switch to a mounted secret, including its non-root file permissions.
openssl rand -hex 32 > "$backup_dir/postgres-password"
"${restore[@]}" stop web worker
{
    cat "$backup_dir/postgres-password"
    cat "$backup_dir/postgres-password"
} | "${restore[@]}" exec -T db psql -U certsight -d certsight -v ON_ERROR_STOP=1 -c '\password certsight'
sudo chown root:1654 "$backup_dir/postgres-password"
sudo chmod 640 "$backup_dir/postgres-password"
POSTGRES_PASSWORD_FILE="$backup_dir/postgres-password" \
    "${restore[@]}" -f compose.secrets.yaml up -d --force-recreate --wait --wait-timeout 180
docker restart "$proxy" >/dev/null
probe_proxy true
"${restore[@]}" stop web worker
echo "Compose backup, restore and PostgreSQL password rotation passed."

export CERTSIGHT_TLS_CERT_FILE="$tls_dir/cert.pem"
export CERTSIGHT_TLS_KEY_FILE="$tls_dir/key.pem"
export CERTSIGHT_HTTPS_PORT=0
tls=("${compose[@]}" -f compose.tls.yaml)
"${tls[@]}" config --quiet
expect_tls_error() {
    local invalid_container="${COMPOSE_PROJECT_NAME}-invalid-tls"
    if timeout 20s "${tls[@]}" run --no-deps --rm -T --name "$invalid_container" "$@" web \
        > "$tls_dir/startup-error.log" 2>&1; then
        echo "Web unexpectedly accepted an invalid TLS configuration" >&2
        return 1
    fi
    if docker container inspect "$invalid_container" >/dev/null 2>&1; then
        docker rm -f "$invalid_container" >/dev/null
    fi
    if ! grep -Fq 'Impossible de charger le certificat HTTPS monté.' "$tls_dir/startup-error.log"; then
        cat "$tls_dir/startup-error.log" >&2
        return 1
    fi
}
expect_tls_error -e Kestrel__Certificates__Default__KeyPath=/run/secrets/missing.key
sudo install -m 000 "$tls_dir/key.pem" "$tls_dir/unreadable.pem"
expect_tls_error -v "$tls_dir/unreadable.pem:/test-key.pem:ro" -e Kestrel__Certificates__Default__KeyPath=/test-key.pem
openssl genpkey -algorithm RSA -pkeyopt rsa_keygen_bits:2048 -out "$tls_dir/wrong.pem"
sudo chown 1654 "$tls_dir/wrong.pem"
expect_tls_error -v "$tls_dir/wrong.pem:/test-key.pem:ro" -e Kestrel__Certificates__Default__KeyPath=/test-key.pem
"${tls[@]}" up -d --wait --wait-timeout 180
status="$(docker run --rm --network "$CERTSIGHT_PROXY_NETWORK" -v "$tls_dir/root.pem:/root.pem:ro" \
    curlimages/curl:8.12.1@sha256:94e9e444bcba979c2ea12e27ae39bee4cd10bc7041a472c4727a558e213744e6 \
    --silent --show-error --output /dev/null --write-out '%{http_code}' --max-time 10 \
    --cacert /root.pem https://certsight-web:8443/healthz/ready)"
test "$status" = 204
echo "Mounted PEM HTTPS passed: the client trusted only the root CA."
