#!/bin/sh
# Starts a Kerberos realm with mock passwords in a folder of the container and runs the arguments there. The
# variables are set for this process only.
set -eu
folder=$(mktemp -d)
trap 'rm -rf "$folder"' EXIT

export KRB5_CONFIG="$folder/krb5.conf" KRB5_KDC_PROFILE="$folder/kdc.conf"
cat > "$KRB5_CONFIG" <<EOF
[libdefaults]
    default_realm = MOCK.TEST
    default_keytab_name = FILE:$folder/host.keytab
    dns_lookup_kdc = false
    dns_lookup_realm = false
    # The default of MIT Kerberos, which some systems change.
    dns_canonicalize_hostname = true
    rdns = false
[realms]
    MOCK.TEST = {
        kdc = 127.0.0.1:8088
    }
[domain_realm]
    .mock.test = MOCK.TEST
EOF
cat > "$KRB5_KDC_PROFILE" <<EOF
[kdcdefaults]
    kdc_listen = 127.0.0.1:8088
    kdc_tcp_listen = 127.0.0.1:8088
[realms]
    MOCK.TEST = {
        database_name = $folder/principal
        key_stash_file = $folder/stash
    }
EOF
{
    kdb5_util create -s -P mock-master
    kadmin.local -q "addprinc -pw mock-password tester"
    for name in host real wrong; do
        kadmin.local -q "addprinc -randkey host/$name.mock.test"
        kadmin.local -q "ktadd -k $folder/host.keytab host/$name.mock.test"
    done
    # For this name the realm and the host have different keys.
    kadmin.local -q "cpw -randkey host/wrong.mock.test"
} > "$folder/log" 2>&1 || { cat "$folder/log" >&2; exit 1; }
krb5kdc -n >> "$folder/log" 2>&1 &
trap 'kill $!; rm -rf "$folder"' EXIT

export KRB5CCNAME="FILE:$folder/tickets" QPORTICO_TEST_REALM=MOCK.TEST
tries=0
# Forwardable, so that a client that passes credentials on would be noticed.
until echo mock-password | kinit -f tester >> "$folder/log" 2>&1; do
    tries=$((tries + 1))
    [ "$tries" -lt 50 ] || { cat "$folder/log" >&2; exit 1; }
    sleep 0.2
done
"$@"
