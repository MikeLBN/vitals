import json, sys
# Builds Libre Hardware Monitor style data.json fixtures (the tree its Remote Web Server sends).
nid = [0]
def node(text, children=None, **kw):
    n = {"id": nid[0], "Text": text, "Min": "", "Value": "", "Max": ""}
    nid[0] += 1
    n.update(kw)
    n["Children"] = children or []
    n.setdefault("ImageURL", "images_icon/computer.png")
    return n
FMT = {"Temperature": ("{:.1f} °C", 1), "Load": ("{:.1f} %", 1), "Clock": ("{:.1f} MHz", 1), "Power": ("{:.1f} W", 1),
       "Voltage": ("{:.3f} V", 3), "Fan": ("{:.0f} RPM", 0), "Data": ("{:.1f} GB", 1), "SmallData": ("{:.1f} MB", 1),
       "Control": ("{:.1f} %", 1), "Throughput": ("{:.1f} B/s", 1)}
def sensor(hw, typ, idx, text, value, style):
    f, _ = FMT[typ]
    pretty = f.format(value)
    sid = "%s/%s/%d" % (hw, typ.lower(), idx)
    n = node(text, SensorId=sid, Type=typ, ImageURL="images/transparent.png")
    if style == "094":   # 0.9.2-0.9.4: no HardwareId, no RawValue, only Value text (Polish: decimal comma; throughput scaled)
        if typ == "Throughput":
            pretty = "{:.1f} KB/s".format(value / 1024) if value < 1048576 else "{:.1f} MB/s".format(value / 1048576)
        n["Value"] = pretty.replace(".", ","); n["Min"] = n["Value"]; n["Max"] = n["Value"]
    elif style == "old":   # 0.9.5-0.9.6: RawValue is text in the PC's language (Polish: decimal comma)
        n["Value"] = pretty.replace(".", ","); n["Min"] = n["Value"]; n["Max"] = n["Value"]
        n["RawValue"] = pretty.replace(".", ","); n["RawMin"] = n["RawValue"]; n["RawMax"] = n["RawValue"]
    else:
        n["Value"] = pretty; n["Min"] = pretty; n["Max"] = pretty
        n["RawValue"] = value; n["RawMin"] = value; n["RawMax"] = value
    return n
def group(text, img, items):
    return node(text, items, ImageURL="images_icon/" + img)
STYLE = ["new"]
def hardware(text, hwid, img, groups):
    if STYLE[0] == "094": return node(text, groups, ImageURL="images_icon/" + img)
    return node(text, groups, HardwareId=hwid, ImageURL="images_icon/" + img)
def build(style):
    nid[0] = 0
    STYLE[0] = style
    S = lambda hw, t, i, n, v: sensor(hw, t, i, n, v, style)
    cpu = "/amdcpu/0"
    cpuhw = hardware("AMD Ryzen 7 5800X", cpu, "cpu.png", [
        group("Voltages", "voltage.png", [S(cpu, "Voltage", 0, "Core (SVI2 TFN)", 1.312)]),
        group("Clocks", "clock.png", [S(cpu, "Clock", i + 1, "Core #%d" % (i + 1), 4450 - i * 37.5) for i in range(8)]),
        group("Temperatures", "temperature.png", [S(cpu, "Temperature", 2, "Core (Tctl/Tdie)", 61.4), S(cpu, "Temperature", 3, "CCD1 (Tdie)", 58.5)]),
        group("Load", "load.png", [S(cpu, "Load", 0, "CPU Total", 23.4)] + [S(cpu, "Load", i + 1, "CPU Core #%d" % (i + 1), 10 + i * 6) for i in range(8)]),
        group("Powers", "power.png", [S(cpu, "Power", 0, "Package", 78.6)]),
    ])
    mb = hardware("ASUS ROG STRIX B550-F GAMING", "/motherboard", "mainboard.png", [
        hardware("Nuvoton NCT6798D", "/lpc/nct6798d/0", "chip.png", [
            group("Voltages", "voltage.png", [S("/lpc/nct6798d/0", "Voltage", 0, "Vcore", 1.304), S("/lpc/nct6798d/0", "Voltage", 1, "+12V", 12.096)]),
            group("Temperatures", "temperature.png", [S("/lpc/nct6798d/0", "Temperature", 0, "CPU", 52.0), S("/lpc/nct6798d/0", "Temperature", 1, "Motherboard", 36.5)]),
            group("Fans", "fan.png", [S("/lpc/nct6798d/0", "Fan", 0, "Fan #1", 1124), S("/lpc/nct6798d/0", "Fan", 1, "Fan #2", 846), S("/lpc/nct6798d/0", "Fan", 2, "Fan #3", 0)]),
            group("Controls", "control.png", [S("/lpc/nct6798d/0", "Control", 0, "Fan Control #1", 42.0)]),
        ])])
    gpu = "/gpu-nvidia/0"
    gpuhw = hardware("NVIDIA GeForce RTX 3070", gpu, "nvidia.png", [
        group("Clocks", "clock.png", [S(gpu, "Clock", 0, "GPU Core", 1905), S(gpu, "Clock", 1, "GPU Memory", 7000.5)]),
        group("Temperatures", "temperature.png", [S(gpu, "Temperature", 0, "GPU Core", 64.0), S(gpu, "Temperature", 2, "GPU Hot Spot", 76.4)]),
        group("Load", "load.png", [S(gpu, "Load", 0, "GPU Core", 87.0), S(gpu, "Load", 1, "GPU Memory Controller", 41.0), S(gpu, "Load", 3, "GPU Memory", 61.2)]),
        group("Fans", "fan.png", [S(gpu, "Fan", 1, "GPU Fan 1", 1630)]),
        group("Powers", "power.png", [S(gpu, "Power", 0, "GPU Package", 196.4)]),
        group("Data", "data.png", [S(gpu, "SmallData", 1, "GPU Memory Used", 5012.0), S(gpu, "SmallData", 2, "GPU Memory Total", 8192.0)]),
    ])
    igpu = "/gpu-intel-integrated/0"
    igpuhw = hardware("Intel(R) UHD Graphics 770", igpu, "intel.png", [group("Load", "load.png", [S(igpu, "Load", 0, "D3D 3D", 3.0)])])
    ram = hardware("Total Memory", "/ram", "ram.png", [
        group("Load", "load.png", [S("/ram", "Load", 0, "Memory", 47.3)]),
        group("Data", "data.png", [S("/ram", "Data", 0, "Memory Used", 15.1), S("/ram", "Data", 1, "Memory Available", 16.8)])])
    nvme = hardware("Samsung SSD 980 PRO 1TB", "/nvme/0", "hdd.png", [
        group("Temperatures", "temperature.png", [S("/nvme/0", "Temperature", 0, "Composite Temperature", 41.0)]),
        group("Load", "load.png", [S("/nvme/0", "Load", 0, "Used Space", 62.5)]),
        group("Throughput", "throughput.png", [S("/nvme/0", "Throughput", 0, "Read Rate", 1234.5)])])
    pc = node("DESKTOP-TEST", [cpuhw, mb, gpuhw, igpuhw, ram, nvme])
    return node("Sensor", [pc])
d = sys.argv[1]
json.dump(build("old"), open(d + "/lhm-0.9.6.json", "w", encoding="utf-8"), ensure_ascii=False)
json.dump(build("new"), open(d + "/lhm-new.json", "w", encoding="utf-8"), ensure_ascii=False)
json.dump(build("094"), open(d + "/lhm-0.9.4.json", "w", encoding="utf-8"), ensure_ascii=False)
