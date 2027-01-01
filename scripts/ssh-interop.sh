#!/usr/bin/env bash
# Runs the tests in qportico-ssh/test/Servers against other SSH servers: OpenSSH, Dropbear and Apache MINA SSHD, old
# and new. Everything runs in containers that share one network with a loopback address only. Not part of the gate. The
# first run downloads the images and the sources. Arguments go to the test runner, for example: -method '*tunnel*'
set -euo pipefail
cd "$(dirname "$0")/.."
if ! docker info > /dev/null 2>&1; then
    echo "ssh-interop: skipped, because Docker does not run here"
    exit 0
fi
umask 022
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
dotnet build qportico-ssh/test/QPortico.Ssh.Tests.csproj -c Release
tests=$PWD/qportico-ssh/test/bin/Release/net10.0
context=qportico-ssh/test/Servers

# image TAG TARGET [BUILD-ARGUMENT...]
image() {
    local tag=$1 target=$2 each arguments=()
    shift 2
    for each in "$@"; do arguments+=(--build-arg "$each"); done
    echo "ssh-interop: image $tag"
    docker build --quiet --target "$target" "${arguments[@]}" --tag "qportico-interop:$tag" "$context" > /dev/null
}
new=(VERSION=2026.95 SHA256=931b8ed5e8f5493951af656bf0e52164e7cc49a073f8942fabb580472680ad36)
old=(VERSION=2019.78 SHA256=525965971272270995364a0eb01f35180d793182e63dd0b0c3eb0292291644a4)
image tests tests
image openssh-current openssh-current
image openssh-7.4 openssh-7.4
image openssh-6.6 openssh-6.6
image dropbear-current dropbear "${new[@]}" OPTIONS=dropbear-usual.h
image dropbear-2019 dropbear "${old[@]}" OPTIONS=dropbear-usual.h
image device dropbear "${new[@]}" OPTIONS=dropbear-device.h CHANNELS=1
image device-weak dropbear "${old[@]}" OPTIONS=dropbear-weak.h CHANNELS=1
image mina mina

work=$(mktemp -d)
started=()
finish() {
    local status=$? each
    for each in "${started[@]}"; do
        [ "$status" = 0 ] || docker logs --tail 60 "$each" 2>&1 | sed "s/^/${each:0:6} /"
        docker rm --force "$each" > /dev/null
    done
}
trap 'finish; rm -rf "$work"' EXIT

mkdir "$work/keys"
for type in ed25519 ecdsa rsa; do
    ssh-keygen -q -t "$type" -N '' -C mock -f "$work/keys/$type"
    cat "$work/keys/$type.pub" >> "$work/keys/authorized_keys"
done
# The servers' accounts read the public keys.
chmod 755 "$work" "$work/keys"

# The tests' container owns the network, and the servers join it.
network=$(docker run --detach --init --network none --user "$(id -u):$(id -g)" \
    --volume "$tests:/tests:ro" --volume "$work/keys:/keys:ro" --entrypoint sleep qportico-interop:tests infinity)
started+=("$network")
servers=
port=2201
# server NAME TAG [HOST-KEY...]
server() {
    local name=$1 tag=$2 container
    shift 2
    container=$(docker run --detach --init --network "container:$network" \
        --volume "$work/keys/authorized_keys:/keys/authorized_keys:ro" "qportico-interop:$tag" "$port" "$@")
    started+=("$container")
    echo "ssh-interop: ${container:0:6} is $name"
    servers+="$name=$port "
    port=$((port + 1))
}
server openssh-current openssh-current ed25519 rsa ecdsa
server openssh-7.4 openssh-7.4 ed25519 rsa ecdsa
server openssh-6.6 openssh-6.6 ed25519 rsa ecdsa
server openssh-6.6-rsa openssh-6.6 rsa
server dropbear-current dropbear-current ed25519 rsa ecdsa
server dropbear-2019 dropbear-2019 rsa
server device device rsa
server device-weak device-weak rsa:1024
server mina mina

docker exec --env "QPORTICO_INTEROP=$servers" --env HOME=/tmp \
    --env "QPORTICO_TRANSFER_MB=${QPORTICO_TRANSFER_MB:-100}" \
    --env "QPORTICO_TEST_WAIT_SECONDS=${QPORTICO_TEST_WAIT_SECONDS:-120}" \
    "$network" dotnet /tests/QPortico.Ssh.Tests.dll -namespace QPortico.Ssh.Tests.Servers "$@"
