"""Read small regions of a monitor shared for Luffy's keyboard controls."""
import struct
import sys
import uuid

try:
    import gi

    gi.require_version("Gst", "1.0")
    gi.require_version("GstVideo", "1.0")
    from gi.repository import Gio, GLib, Gst, GstVideo
except (ImportError, ValueError):
    print("Install python3-gi, gir1.2-gstreamer-1.0 and gir1.2-gst-plugins-base-1.0 "
          "to use Wayland ledges.", file=sys.stderr)
    sys.exit(1)

BUS = "org.freedesktop.portal.Desktop"
DESKTOP = "/org/freedesktop/portal/desktop"
SCREENCAST = "org.freedesktop.portal.ScreenCast"
SESSION = "org.freedesktop.portal.Session"
REGION = struct.Struct("<iiii")


def request(bus, method, signature, args, options):
    token = "luffy_" + uuid.uuid4().hex
    sender = bus.get_unique_name()[1:].replace(".", "_")
    expected = f"{DESKTOP}/request/{sender}/{token}"
    options["handle_token"] = GLib.Variant("s", token)
    loop = GLib.MainLoop()
    response = None
    path = expected

    def received(_bus, _sender, object_path, _interface, _signal, parameters, _data):
        nonlocal response
        if object_path == path:
            response = parameters.unpack()
            loop.quit()

    def parent_closed(_source, _condition):
        loop.quit()
        return True

    subscription = bus.signal_subscribe(
        BUS, "org.freedesktop.portal.Request", "Response", None, None,
        Gio.DBusSignalFlags.NONE, received, None)
    watch = GLib.io_add_watch(sys.stdin, GLib.PRIORITY_DEFAULT, GLib.IO_HUP, parent_closed)
    try:
        path, = bus.call_sync(
            BUS, DESKTOP, SCREENCAST, method, GLib.Variant(signature, (*args, options)),
            GLib.VariantType.new("(o)"), Gio.DBusCallFlags.NONE, 10000, None).unpack()
        loop.run()
    finally:
        bus.signal_unsubscribe(subscription)
        GLib.source_remove(watch)
    if response is None:
        raise RuntimeError("Stopwatch closed while waiting for monitor sharing.")
    status, results = response
    if status != 0:
        raise RuntimeError("Monitor sharing was cancelled or declined.")
    return results


def send_regions(pipeline, width, height):
    sink = pipeline.get_by_name("regions")
    sample = sink.emit("try-pull-sample", 5 * Gst.SECOND)
    if sample is None:
        raise RuntimeError("The shared monitor did not provide a frame.")
    output = sys.stdout.buffer
    output.write(b"R")
    output.flush()
    while header := sys.stdin.buffer.read(REGION.size):
        if len(header) != REGION.size:
            break
        x, y, w, h = REGION.unpack(header)
        if x < 0 or y < 0 or w <= 0 or h <= 0 or x + w > width or y + h > height:
            raise ValueError("Invalid monitor sampling region.")
        if sink.get_property("eos") or pipeline.get_bus().pop_filtered(Gst.MessageType.ERROR):
            raise RuntimeError("Monitor sharing ended.")
        newest = sink.emit("try-pull-sample", 0)
        if newest is not None:
            sample = newest
        buffer = sample.get_buffer()
        meta = GstVideo.buffer_get_video_meta(buffer)
        info = meta or GstVideo.VideoInfo.new_from_caps(sample.get_caps())
        stride, offset = info.stride[0], info.offset[0]
        for row in range(y, y + h):
            data = buffer.extract_dup(offset + row * stride + x * 4, w * 4)
            if len(data) != w * 4:
                raise RuntimeError("Incomplete monitor frame.")
            output.write(data)
        output.flush()


def main():
    width, height = map(int, sys.argv[1:3])
    parent = sys.argv[3]
    Gst.init(None)
    if Gst.ElementFactory.find("pipewiresrc") is None:
        raise RuntimeError("Install the gstreamer1.0-pipewire package to use Wayland ledges.")
    bus = Gio.bus_get_sync(Gio.BusType.SESSION, None)
    session = request(bus, "CreateSession", "(a{sv})", (), {
        "session_handle_token": GLib.Variant("s", "luffy_" + uuid.uuid4().hex),
    })["session_handle"]
    pipeline = None
    try:
        request(bus, "SelectSources", "(oa{sv})", (session,), {
            "types": GLib.Variant("u", 1),  # Monitor only
            "multiple": GLib.Variant("b", False),
        })
        streams = request(bus, "Start", "(osa{sv})", (session, parent), {})["streams"]
        (node, properties), = streams
        size = properties.get("size")
        if size and (min(size) <= 0 or abs((size[0] / size[1]) / (width / height) - 1) > .02):
            raise RuntimeError("Choose the monitor where Luffy is standing.")
        reply, fds = bus.call_with_unix_fd_list_sync(
            BUS, DESKTOP, SCREENCAST, "OpenPipeWireRemote", GLib.Variant("(oa{sv})", (session, {})),
            GLib.VariantType.new("(h)"), Gio.DBusCallFlags.NONE, 10000, None, None)
        fd = fds.get(reply.unpack()[0])
        pipeline = Gst.parse_launch(
            f"pipewiresrc fd={fd} path={node} ! videoconvert ! videoscale method=0 ! "
            f"video/x-raw,format=BGRx,width={width},height={height},pixel-aspect-ratio=1/1 ! "
            "appsink name=regions max-buffers=1 drop=true sync=false")
        pipeline.set_state(Gst.State.PLAYING)
        send_regions(pipeline, width, height)
    finally:
        if pipeline is not None:
            pipeline.set_state(Gst.State.NULL)
        try:
            bus.call_sync(BUS, session, SESSION, "Close", None, None,
                          Gio.DBusCallFlags.NONE, 1000, None)
        except GLib.Error:
            pass


if __name__ == "__main__":
    try:
        main()
    except (GLib.Error, OSError, RuntimeError, ValueError) as error:
        print(error, file=sys.stderr)
        sys.exit(1)
