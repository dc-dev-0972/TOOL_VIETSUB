import contextlib
import json
import pathlib
import sys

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

    # Giữ stdout chỉ dành cho JSON protocol của desktop host.
    with contextlib.redirect_stdout(sys.stderr):
        import soundfile
        from vieneu import Vieneu

        tts = Vieneu(
            mode=request.get("mode", "v3turbo"),
            backend=request.get("backend", "onnx"),
            precision=request.get("precision", "int8"),
        )
        if stream_events:
            emit({"type": "model_loaded", "total": len(items)})

        written = []
        if not bool(request.get("prepareOnly", False)):
            for fallback_index, item in enumerate(items):
                index = int(item.get("index", fallback_index))
                if stream_events:
                    emit({"type": "item_started", "index": index, "written": len(written), "total": len(items)})
                output_path = pathlib.Path(item["outputPath"]).resolve()
                output_path.parent.mkdir(parents=True, exist_ok=True)
                waveform = tts.infer(str(item["text"]), voice=str(item["voice"]))
                soundfile.write(
                    str(output_path),
                    waveform,
                    int(tts.sample_rate),
                    subtype="PCM_16",
                )
                written.append(str(output_path))
                if stream_events:
                    emit({"type": "item_completed", "index": index, "written": len(written), "total": len(items)})

    if stream_events:
        emit({"type": "completed", "written": len(written), "total": len(items)})
    else:
        json.dump({"written": written}, sys.stdout, ensure_ascii=False)


if __name__ == "__main__":
    main()
