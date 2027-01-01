#!/bin/sh
# serve.sh KIND PORT HOST-KEY... : runs an SSH server on loopback in this container, which has only the network of the
# test. A host key is TYPE or TYPE:BITS. The keys that may log in are in /keys/authorized_keys.
set -eu
kind=$1 port=$2
shift 2

home=$(sed -n 's/^tester:.*:\(.*\):[^:]*$/\1/p' /etc/passwd)
folder=/run/server
mkdir -p "$home/.ssh" /run/sshd /var/run/sshd "$folder"
cp /keys/authorized_keys "$home/.ssh/"
chown -R tester "$home/.ssh"
chmod 700 "$home/.ssh"
chmod 600 "$home/.ssh/authorized_keys"

mkfifo /run/hangup
chmod 666 /run/hangup
while true; do
    # Each open waits for the next writer.
    read -r process < /run/hangup && kill -9 "$process" || true
done &

set -- "$@" --
while [ "$1" != -- ]; do
    type=${1%%:*} file=$folder/$1
    case $1 in *:*) bits=${1#*:} ;; *) bits= ;; esac
    if [ "$kind" = openssh ]; then
        ssh-keygen -q -t "$type" ${bits:+-b "$bits"} -N '' -f "$file"
        set -- "$@" -h "$file"
    else
        dropbearkey -t "$type" ${bits:+-s "$bits"} -f "$file" > /dev/null
        set -- "$@" -r "$file"
    fi
    shift
done
shift

if [ "$kind" = dropbear ]; then
    exec dropbear -F -E -p "127.0.0.1:$port" "$@"
fi
cat > "$folder/config" <<EOF
Port $port
ListenAddress 127.0.0.1
PidFile none
StrictModes no
UsePAM yes
PasswordAuthentication yes
ChallengeResponseAuthentication yes
RekeyLimit 5M
EOF
# From 9.8 on, failed logins from one address slow down all others from it.
if ! sshd -t -f /dev/null -o PerSourcePenalties=no 2>&1 | grep -q PerSourcePenalties; then
    echo 'PerSourcePenalties no' >> "$folder/config"
fi
exec "$(command -v sshd)" -D -e -f "$folder/config" "$@"
