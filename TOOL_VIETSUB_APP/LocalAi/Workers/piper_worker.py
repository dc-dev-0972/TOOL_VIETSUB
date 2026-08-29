import contextlib
import json
import pathlib
import sys
import wave

sys.stdout.reconfigure(encoding="utf-8")
sys.stderr.reconfigure(encoding="utf-8")
PROTOCOL_STDOUT = sys.stdout


def emit(event: dict) -> None:
    PROTOCOL_STDOUT.write(json.dumps(event, ensure_ascii=False) + "\n")
    PROTOCOL_STDOUT.flush()


def main() -> None:
    with open(sys.argv[1], "r", encoding="utf-8") as request_file:
        request = json.load(request_file)
    stream_events = bool(request.get("streamEvents", False))
    items = request.get("items", [])
    if stream_events:
        emit({"type": "started", "total": len(items)})

    # Third-party packages occasionally print diagnostics to stdout. Keep stdout
    # exclusively for the desktop JSON/JSONL protocol.
    with contextlib.redirect_stdout(sys.stderr):
        from piper import PiperVoice, SynthesisConfig

        model_path = pathlib.Path(request["modelPath"]).resolve(strict=True)
        config_path = pathlib.Path(request["configPath"]).resolve(strict=True)
        voice = PiperVoice.load(str(model_path), config_path=str(config_path), use_cuda=False)
        synthesis_config = SynthesisConfig(
            volume=float(request.get("volume", 1.0)),
            length_scale=float(request.get("lengthScale", 1.0)),
            normalize_audio=True,
        )
        written = []
        if stream_events:
            emit({"type": "model_loaded", "total": len(items)})
        for fallback_index, item in enumerate(items):
            index = int(item.get("index", fallback_index))
            if stream_events:
                emit({"type": "item_started", "index": index, "written": len(written), "total": len(items)})
            output_path = pathlib.Path(item["outputPath"]).resolve()
            output_path.parent.mkdir(parents=True, exist_ok=True)
            with wave.open(str(output_path), "wb") as wave_file:
                voice.synthesize_wav(str(item["text"]), wave_file, syn_config=synthesis_config)
            written.append(str(output_path))
            if stream_events:
                emit({"type": "item_completed", "index": index, "written": len(written), "total": len(items)})

    if stream_events:
        emit({"type": "completed", "written": len(written), "total": len(items)})
    else:
        json.dump({"written": written}, sys.stdout, ensure_ascii=False)


if __name__ == "__main__":
    main()
