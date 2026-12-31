#!/bin/sh
# The test provider's certificate, for compose.yml: the app accepts a provider only at an https
# address. A certificate authority is made for the run, signs the provider's certificate for the
# name `oidc`, and is added to the authorities the app trusts (trusted.pem, its SSL_CERT_FILE).
# Its key is thrown away at once: nothing else can be signed with it. Made again at each start.
# It signs a second certificate, for the names of the outside sources that sources.mjs answers as.
set -eu
cd /certs
rm -f ./*

openssl req -x509 -newkey rsa:2048 -nodes -days 2 -subj '/CN=respawn end-to-end tests' \
    -keyout ca.key -out ca.pem 2> /dev/null
openssl req -newkey rsa:2048 -nodes -subj '/CN=oidc' -keyout oidc.key -out oidc.csr 2> /dev/null
printf '%s\n' 'subjectAltName=DNS:oidc' 'basicConstraints=CA:FALSE' \
    'keyUsage=digitalSignature,keyEncipherment' 'extendedKeyUsage=serverAuth' > oidc.ext
openssl x509 -req -in oidc.csr -CA ca.pem -CAkey ca.key -CAcreateserial -days 2 -extfile oidc.ext \
    -out oidc.pem 2> /dev/null
# The provider reads a PKCS#12 keystore. Its password protects nothing that outlives the run.
openssl pkcs12 -export -in oidc.pem -inkey oidc.key -passout pass:e2e -out oidc.p12

sources='api.steampowered.com store.steampowered.com shared.steamstatic.com steamcommunity.com api.igdb.com id.twitch.tv images.igdb.com'
openssl req -newkey rsa:2048 -nodes -subj '/CN=test sources' -keyout sources.key -out sources.csr 2> /dev/null
printf '%s\n' "subjectAltName=$(printf 'DNS:%s,' $sources | sed 's/,$//')" 'basicConstraints=CA:FALSE' \
    'keyUsage=digitalSignature,keyEncipherment' 'extendedKeyUsage=serverAuth' > sources.ext
openssl x509 -req -in sources.csr -CA ca.pem -CAkey ca.key -CAcreateserial -days 2 -extfile sources.ext \
    -out sources.pem 2> /dev/null

cat /etc/ssl/certs/ca-certificates.crt ca.pem > trusted.pem
rm -f ca.key ca.srl oidc.key oidc.csr oidc.ext sources.csr sources.ext
chmod 0444 ./*
echo "Certificates made for oidc and for the test sources."
