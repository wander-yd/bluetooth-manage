#!/bin/sh
# Builds and tests the phone app. Needs apt: aapt apksigner zipalign dalvik-exchange libandroid-23-java.
# KEY is the signing key (PKCS12) and KEYPASS its password. Neither belongs in the repository.
# An update only installs over an app signed with the same key.
set -e
cd "$(dirname "$0")"
: "${KEY:?set KEY to the signing key file}" "${KEYPASS:?set KEYPASS}"
export KEYPASS
J=/usr/lib/android-sdk/platforms/android-23/android.jar
rm -rf out && mkdir -p out/classes out/tests
javac -encoding UTF-8 -d out/tests src/app/earswitch/Protocol.java src/app/earswitch/Switcher.java tests/Tests.java
java -Dfile.encoding=UTF-8 -Dstdout.encoding=UTF-8 -cp out/tests app.earswitch.Tests
javac -encoding UTF-8 -nowarn -source 8 -target 8 -bootclasspath $J -d out/classes src/app/earswitch/*.java
dalvik-exchange --dex --min-sdk-version=26 --output=out/classes.dex out/classes
aapt package -f -M AndroidManifest.xml -S res -I $J -F out/a.apk
(cd out && aapt add a.apk classes.dex >/dev/null)
zipalign -f 4 out/a.apk out/b.apk
apksigner sign --ks "$KEY" --ks-type PKCS12 --ks-pass env:KEYPASS --min-sdk-version 26 --out out/EarSwitch.apk out/b.apk
apksigner verify --min-sdk-version 26 out/EarSwitch.apk && echo "built out/EarSwitch.apk"
