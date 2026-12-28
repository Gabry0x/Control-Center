// Ponte Wi-Fi → Bluetooth per le luci dell'app MeRGBW, comandato da Aurora (documentation/MERGBW.md).
// Fa solo da tramite: i comandi li costruisce l'agent, così il protocollo si corregge senza ricaricare la scheda.
//
//   UDP 48900  "MERGBW?"                     → {"mergbw":1,"lights":[{"mac","name","adv"}]}
//   HTTP GET   /lights                       → lo stesso JSON
//   HTTP POST  /write?mac=AA:..&data=55..,55..   (header X-Mergbw: 1)
//
// Scheda: ESP32 (anche S3/C3). Libreria: NimBLE-Arduino 2.x.
#include <WiFi.h>
#include <WebServer.h>
#include <WiFiUdp.h>
#include <NimBLEDevice.h>
#include <mutex>
#include "secrets.h"

static const uint16_t UDP_PORT = 48900;
static const uint32_t SCAN_MS = 4000;
static const uint32_t SCAN_EVERY_MS = 60000;
static const uint32_t IDLE_MS = 20000;  // poi si scollega, così l'app MeRGBW può ricollegarsi
static const int MAX_LIGHTS = 8;

struct Light {
  String mac, name, adv;
  uint8_t addrType = 0;
  NimBLEClient* client = nullptr;
  uint32_t used = 0;
};

Light lights[MAX_LIGHTS];
int lightCount = 0;
std::mutex lightsLock;  // la ricerca BLE scrive da un altro task

WebServer http(80);
WiFiUDP udp;
uint32_t lastScan = 0;

static String toHex(const std::string& s) {
  String out;
  char b[3];
  for (unsigned char c : s) { snprintf(b, sizeof(b), "%02x", c); out += b; }
  return out;
}

static String jsonText(const std::string& s) {
  String out;
  for (char c : s)
    if (c >= 32 && c < 127 && c != '"' && c != '\\') out += c;
  return out;
}

class Found : public NimBLEScanCallbacks {
  void onResult(const NimBLEAdvertisedDevice* d) override {
    // Le luci MeRGBW si annunciano con il servizio 0x3519.
    if (!d->isAdvertisingService(NimBLEUUID((uint16_t)0x3519))) return;
    String mac = String(d->getAddress().toString().c_str());
    mac.toUpperCase();
    std::lock_guard<std::mutex> guard(lightsLock);
    int i = 0;
    while (i < lightCount && lights[i].mac != mac) i++;
    if (i == MAX_LIGHTS) return;
    if (i == lightCount) {
      lights[i].mac = mac;  // scritto una volta sola: l'altro task lo legge
      lightCount++;
    }
    lights[i].addrType = d->getAddress().getType();
    if (d->haveName()) lights[i].name = jsonText(d->getName());
    if (d->haveManufacturerData()) lights[i].adv = toHex(d->getManufacturerData());
  }
} found;

static void startScan() {
  if (NimBLEDevice::getScan()->isScanning()) return;
  lastScan = millis();
  NimBLEDevice::getScan()->start(SCAN_MS, false);
}

static String lightsJson() {
  std::lock_guard<std::mutex> guard(lightsLock);
  String json = "{\"mergbw\":1,\"lights\":[";
  for (int i = 0; i < lightCount; i++) {
    if (i) json += ',';
    json += "{\"mac\":\"" + lights[i].mac + "\",\"name\":\"" + lights[i].name + "\",\"adv\":\"" + lights[i].adv + "\"}";
  }
  return json + "]}";
}

static void release(Light& l) {
  if (!l.client) return;
  l.client->disconnect();
  NimBLEDevice::deleteClient(l.client);
  l.client = nullptr;
}

static NimBLERemoteCharacteristic* connectLight(Light& l) {
  if (!l.client || !l.client->isConnected()) {
    release(l);
    NimBLEDevice::getScan()->stop();  // non si può cercare e collegarsi insieme
    // Al massimo due collegamenti aperti: si libera il meno recente.
    int open = 0, oldest = -1;
    for (int i = 0; i < lightCount; i++)
      if (lights[i].client) {
        open++;
        if (oldest < 0 || lights[i].used < lights[oldest].used) oldest = i;
      }
    if (open >= 2) release(lights[oldest]);
    l.client = NimBLEDevice::createClient();
    if (!l.client) return nullptr;
    l.client->setConnectTimeout(3000);
    if (!l.client->connect(NimBLEAddress(std::string(l.mac.c_str()), l.addrType))) {
      release(l);
      return nullptr;
    }
  }
  NimBLERemoteService* service = l.client->getService(NimBLEUUID((uint16_t)0xFFF0));
  return service ? service->getCharacteristic(NimBLEUUID((uint16_t)0xFFF3)) : nullptr;
}

static int nibble(char c) {
  if (c >= '0' && c <= '9') return c - '0';
  c |= 32;
  return c >= 'a' && c <= 'f' ? c - 'a' + 10 : -1;
}

// "55..": un comando MeRGBW (al massimo 32 byte), solo cifre esadecimali.
static int parseFrame(const String& hex, uint8_t* out) {
  int n = hex.length();
  if (n < 10 || n > 64 || n % 2) return 0;
  for (int i = 0; i < n; i += 2) {
    int hi = nibble(hex[i]), lo = nibble(hex[i + 1]);
    if (hi < 0 || lo < 0) return 0;
    out[i / 2] = hi << 4 | lo;
  }
  return out[0] == 0x55 ? n / 2 : 0;
}

static void handleWrite() {
  // L'header personalizzato impedisce a una pagina web aperta in casa di comandare le luci.
  if (http.header("X-Mergbw") != "1") return http.send(403, "text/plain", "manca X-Mergbw");
  String mac = http.arg("mac");
  mac.toUpperCase();
  Light* light = nullptr;
  {
    std::lock_guard<std::mutex> guard(lightsLock);
    for (int i = 0; i < lightCount; i++)
      if (lights[i].mac == mac) light = &lights[i];
  }
  if (!light) {
    startScan();
    return http.send(404, "text/plain", "Luce non vista dal ponte: controlla che sia accesa e vicina");
  }
  NimBLERemoteCharacteristic* ch = connectLight(*light);
  if (!ch) {
    release(*light);
    return http.send(502, "text/plain", "La luce non si collega: chiudi l'app MeRGBW sul telefono");
  }
  light->used = millis();
  String data = http.arg("data");
  int from = 0;
  while (from < (int)data.length()) {
    int to = data.indexOf(',', from);
    if (to < 0) to = data.length();
    uint8_t frame[32];
    int len = parseFrame(data.substring(from, to), frame);
    if (!len) return http.send(400, "text/plain", "Comando non valido");
    if (!ch->writeValue(frame, len, true)) {
      release(*light);
      return http.send(502, "text/plain", "La luce ha rifiutato il comando");
    }
    delay(50);
    from = to + 1;
  }
  http.send(200, "text/plain", "ok");
}

void setup() {
  Serial.begin(115200);
  WiFi.mode(WIFI_STA);
  WiFi.setHostname("mergbw-bridge");
  WiFi.begin(WIFI_SSID, WIFI_PASSWORD);
  while (WiFi.status() != WL_CONNECTED) delay(300);
  Serial.print("Ponte MeRGBW pronto: ");
  Serial.println(WiFi.localIP());

  NimBLEDevice::init("");
  NimBLEScan* scan = NimBLEDevice::getScan();
  scan->setScanCallbacks(&found, false);
  scan->setActiveScan(true);
  // La radio è condivisa col Wi-Fi: la ricerca non la occupa tutta.
  scan->setInterval(100);
  scan->setWindow(60);
  scan->setMaxResults(0);
  startScan();

  const char* headers[] = {"X-Mergbw"};
  http.collectHeaders(headers, 1);
  http.on("/lights", HTTP_GET, []() { http.send(200, "application/json", lightsJson()); });
  http.on("/write", HTTP_POST, handleWrite);
  http.begin();
  udp.begin(UDP_PORT);
}

void loop() {
  http.handleClient();

  if (udp.parsePacket() > 0) {
    char msg[8] = {0};
    udp.read(msg, sizeof(msg) - 1);
    if (strcmp(msg, "MERGBW?") == 0) {
      udp.beginPacket(udp.remoteIP(), udp.remotePort());
      udp.print(lightsJson());
      udp.endPacket();
      if (millis() - lastScan > 10000) startScan();
    }
  }

  bool busy = false;
  for (int i = 0; i < lightCount; i++) {
    if (lights[i].client && millis() - lights[i].used > IDLE_MS) release(lights[i]);
    if (lights[i].client) busy = true;
  }
  if (!busy && millis() - lastScan > SCAN_EVERY_MS) startScan();
  delay(2);
}
