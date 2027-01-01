#!/usr/bin/env bash
# Runs KerberosTests in a container without a network, against a realm and an sshd of its own. Build the tests
# first. The computer's tickets and Kerberos settings are not in the container.
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
output=${1:-$here/../bin/Debug/net10.0}
image=qportico-kerberos-test

docker build --quiet --tag "$image" "$here" > /dev/null
exec docker run --rm --init --network none --hostname host.mock.test \
    --volume "$here/hosts:/etc/hosts:ro" \
    --volume "${DOTNET_ROOT:-$HOME/.dotnet}:/dotnet:ro" \
    --volume "$(cd "$output" && pwd):/tests:ro" \
    "$image" /dotnet/dotnet /tests/QPortico.Ssh.Tests.dll \
    -class QPortico.Ssh.Tests.OpenSsh.KerberosTests
