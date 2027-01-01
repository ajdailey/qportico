# A Kerberos realm and an OpenSSH server for KerberosTests. run.sh builds and starts it.
FROM fedora:44
RUN dnf -y --setopt=install_weak_deps=False install \
        krb5-server krb5-workstation openssh-server openssh-clients libicu procps-ng \
    && dnf clean all \
    && useradd --uid 4711 --create-home tester
COPY realm.sh /realm.sh
USER tester
ENTRYPOINT ["/bin/sh", "/realm.sh"]
