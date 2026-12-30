"""Add the exact synthetic WAV check set to a temporary simulator project."""

import wave

FILES = {"01-Pulse-120.wav": 36, "02-Pulse-125.wav": 36, "03-Pulse-118.wav": 36, "04-NoGrid.wav": 8}


def attach(objects, app_id, main_group, directory):
    resources = next(objects[key] for key in objects[app_id]["buildPhases"]
                     if objects[key]["isa"] == "PBXResourcesBuildPhase")
    for index, (filename, seconds) in enumerate(FILES.items()):
        source = directory / filename
        with wave.open(str(source), "rb") as wav:
            if (wav.getnchannels(), wav.getsampwidth(), wav.getframerate(), wav.getnframes()) != (
                    2, 2, 44100, 44100 * seconds):
                raise ValueError(f"Invalid signal {filename}")
        file_id, build_id = [f"A11D01{index:016X}{kind:02X}" for kind in (1, 2)]
        if file_id in objects or build_id in objects:
            raise ValueError("Duplicate PBX object")
        objects[file_id] = {"isa": "PBXFileReference", "lastKnownFileType": "audio.wav",
                            "name": filename, "path": str(source), "sourceTree": "<absolute>"}
        objects[build_id] = {"isa": "PBXBuildFile", "fileRef": file_id}
        objects[main_group]["children"].append(file_id)
        resources["files"].append(build_id)
