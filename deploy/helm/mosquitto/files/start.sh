# mosquitto reads its certificate at start and on SIGHUP, so without this a renewed one is
# never served and every device is refused once the old one expires.
certificate() { cksum /mosquitto/tls/tls.crt /mosquitto/tls/tls.key; }

served=$(certificate)
(
  while sleep "${CERTIFICATE_CHECK_SECONDS:-60}"; do
    current=$(certificate) || continue
    if [ "$current" != "$served" ]; then
      echo "certificate changed, reloading"
      kill -HUP $$ && served=$current
    fi
  done
) &

exec /usr/local/sbin/mosquitto -c /mosquitto/config/mosquitto.conf
