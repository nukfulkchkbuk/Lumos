"""Private line-oriented protocol between the WPF process and the lamp controller."""
import json
import sys
import threading
import contextlib

from lumos import Controller, Problem


def dispatch(controller, request):
    command = request['command']
    if command == 'state':
        return controller.state()
    try:
        with controller.lock:
            return controller.command(command, request.get("data", {}))
    except Problem as exc:
        return {"failure": str(exc)}
    except Exception:
        if command in ('qr', 'finish'):
            return {"failure": "Pairing failed. Check your internet connection and request a new code."}
        return {"failure": "Lumos couldn’t complete that action. Check the bulb and try again."}


def main():
    output = sys.stdout
    # Reserve stdout for replies, even if a device library prints diagnostic messages.
    with contextlib.redirect_stdout(sys.stderr):
        controller = Controller()
        threading.Thread(target=controller.worker, daemon=True).start()
        try:
            for line in sys.stdin:
                request = json.loads(line)
                result = dispatch(controller, request)
                print(json.dumps(result), file=output, flush=True)
                del result, request, line
        finally:
            with controller.lock:
                controller.end_preview()


if __name__ == '__main__':
    main()
