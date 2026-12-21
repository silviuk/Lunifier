import re
import subprocess


class DisplayInput:
    names = ("DisplayPort 1", "HDMI 1", "HDMI 2")
    codes = (15, 17, 18)

    @staticmethod
    def invoke(*args):
        try:
            return subprocess.run(["ddcutil", "--display", "1", *args], check=True,
                                  capture_output=True, timeout=10, text=True).stdout
        except FileNotFoundError:
            raise ValueError("Install ddcutil to use monitor input control.") from None
        except (subprocess.TimeoutExpired, subprocess.CalledProcessError):
            raise ValueError("Check display 1, DDC/CI and I²C permissions.") from None

    def inputs(self):
        raw = self.invoke("capabilities", "--terse")
        match = re.search(r"(?:^|[\s()])60\s*\(([0-9a-f\s]+)\)", raw, re.I)
        return match[1].upper().split() if match else []

    def discover(self):
        inputs = self.inputs()
        return " · ".join(name for name, code in zip(self.names, self.codes)
                          if f"{code:02X}" in inputs) or "No supported inputs reported."

    def send(self, channel):
        if type(channel) is not int or channel not in (1, 2, 3):
            raise ValueError("Choose a valid input.")
        code = self.codes[channel-1]
        if f"{code:02X}" not in self.inputs():
            return "Display does not advertise this input."
        self.invoke("setvcp", "60", str(code))
        return f"Requested {self.names[channel-1]}."
