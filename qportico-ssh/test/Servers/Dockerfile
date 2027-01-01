# The servers of the tests in this folder, one target each, and the image the tests run in. scripts/ssh-interop.sh
# builds and starts them. Every account and password here is a mock.

# Current OpenSSH, with PAM for the keyboard-interactive login.
FROM alpine:3 AS openssh-current
RUN apk add --no-cache openssh-server-pam openssh-keygen openssh-sftp-server linux-pam \
    && ln -sf /usr/sbin/sshd.pam /usr/sbin/sshd \
    && adduser -D tester && echo tester:mock-password | chpasswd
COPY serve.sh hangup /
ENTRYPOINT ["/bin/sh", "/serve.sh", "openssh"]

# OpenSSH 7.4. The release is out of support; its packages are in the vault.
FROM centos:7 AS openssh-7.4
RUN sed -i -e '/^mirrorlist/d' -e 's|^#baseurl=http://mirror.centos.org|baseurl=https://vault.centos.org|' \
        /etc/yum.repos.d/CentOS-*.repo \
    && yum -y install openssh-server && yum clean all \
    && sed -i '/pam_loginuid/d' /etc/pam.d/sshd \
    && useradd -m tester && echo tester:mock-password | chpasswd
COPY serve.sh hangup /
ENTRYPOINT ["/bin/sh", "/serve.sh", "openssh"]

# OpenSSH 6.6.
FROM ubuntu:14.04 AS openssh-6.6
RUN apt-get update && apt-get install -y --no-install-recommends openssh-server \
    && sed -i '/pam_loginuid/d' /etc/pam.d/sshd \
    && useradd -m tester && echo tester:mock-password | chpasswd
COPY serve.sh hangup /
ENTRYPOINT ["/bin/sh", "/serve.sh", "openssh"]

# Dropbear from its source. OPTIONS names a file of build options, CHANNELS the most channels of a connection.
FROM alpine:3 AS dropbear-build
ARG VERSION SHA256 OPTIONS CHANNELS=1000
RUN apk add --no-cache build-base zlib-dev linux-headers
ADD https://matt.ucc.asn.au/dropbear/releases/dropbear-$VERSION.tar.bz2 /source.tar.bz2
COPY $OPTIONS /localoptions.h
# New keys after 5 MB, not after 1 GB, so that a test sees them.
RUN echo "$SHA256  /source.tar.bz2" | sha256sum -c && mkdir /source \
    && tar -xjf /source.tar.bz2 -C /source --strip-components=1 && cd /source \
    && file=$(find . -name sysoptions.h) \
    && sed -i -e 's/^\(#define KEX_REKEY_DATA\)[ \t]*[^ \t]*/\1 5000000/' \
        -e "s/^\(#define MAX_CHANNELS\)[ \t]*[^ \t]*/\1 $CHANNELS/" "$file" \
    && grep -q 'KEX_REKEY_DATA 5000000' "$file" && grep -q "MAX_CHANNELS $CHANNELS" "$file" \
    && cp /localoptions.h . && ./configure --disable-lastlog --disable-wtmp --disable-utmp > /dev/null \
    && make PROGRAMS="dropbear dropbearkey" > /dev/null

FROM alpine:3 AS dropbear
RUN apk add --no-cache zlib && adduser -D tester && echo tester:mock-password | chpasswd
COPY --from=dropbear-build /source/dropbear /source/dropbearkey /usr/local/bin/
COPY serve.sh hangup /
ENTRYPOINT ["/bin/sh", "/serve.sh", "dropbear"]

# Apache MINA SSHD, with the small server in MinaServer.java around it.
FROM eclipse-temurin:21-jdk AS mina
WORKDIR /mina
ADD --chmod=644 https://repo1.maven.org/maven2/org/apache/sshd/sshd-core/2.21.0/sshd-core-2.21.0.jar \
    https://repo1.maven.org/maven2/org/apache/sshd/sshd-common/2.21.0/sshd-common-2.21.0.jar \
    https://repo1.maven.org/maven2/org/bouncycastle/bcprov-jdk18on/1.87/bcprov-jdk18on-1.87.jar \
    https://repo1.maven.org/maven2/org/slf4j/slf4j-api/1.7.36/slf4j-api-1.7.36.jar \
    https://repo1.maven.org/maven2/org/slf4j/slf4j-simple/1.7.36/slf4j-simple-1.7.36.jar /mina/
COPY MinaServer.java SHA256SUMS /mina/
RUN sha256sum -c SHA256SUMS && javac -cp '*' MinaServer.java
USER 4711
ENTRYPOINT ["java", "-cp", "/mina:/mina/*", "MinaServer"]

FROM mcr.microsoft.com/dotnet/runtime:10.0 AS tests
