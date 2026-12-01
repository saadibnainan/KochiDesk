# Phone over Wi-Fi

Android 11 and newer can do everything over Wi-Fi with **Wireless debugging** — no cable after the first pairing. Both
devices must be on the same network. (Older phones: connect once over USB and use KochiDesk's own Wi-Fi pairing,
Settings › Wi-Fi, below.)

## Wireless debugging (recommended)

1. Settings › Developer options › **Wireless debugging** on.
2. Tap **Pair device with pairing code**. The phone shows `IP address & Port` and a six-digit code.
3. On the computer: `kochidesk pair` and type both. Or with plain adb: `adb pair 192.168.1.23:37099 123456`.
4. Connect: `kochidesk connect` finds the phone on the network (mDNS). Or `adb connect <IP:port>` with the address on the
   Wireless debugging screen (it differs from the pairing port).
5. Install: `kochidesk install-apk`.

The `kochidesk-adb` user service reconnects every 15 s if the link drops (the phone sleeps, the Wi-Fi blinks, or Android
picks a new port). Pairing survives reboots; you pair again only after *Revoke debugging authorisations* or a reset.

## KochiDesk's own Wi-Fi link

With USB debugging set up once, the panel can also use its own encrypted Wi-Fi connection, which keeps working when
adb is gone:

1. Settings (on the computer) › **Wi-Fi** › turn on. The agent listens on port 8776, TLS only.
2. Allow it through the firewall for your local network only, e.g. with ufw:
   `sudo ufw allow from 192.168.0.0/16 to any port 8776 proto tcp`.
3. Scan the QR code with the phone's camera; it opens `kochidesk://pair…` in the app (no web page, no internet).
   Compare the short check code (like `AB12 CD34`) on both screens, then confirm.

Turn it off again in the same place; Settings › Phones lists paired phones and can revoke them.
