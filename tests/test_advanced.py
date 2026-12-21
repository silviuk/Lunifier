from unittest.mock import Mock, patch
from lunifier import edge_detector as module


def knocks(sequence):
    trigger = Mock()
    detector = module.ScreenEdgeDetector(knock_enabled=True, hold_delay_ms=50,
                                         on_trigger_callback=trigger)
    detector._running = True
    clock = Mock()
    clock.time.side_effect = [100 + i * .07 for i in range(len(sequence))]
    clock.sleep.side_effect = lambda _: setattr(detector, "_running", clock.sleep.call_count < len(sequence))
    contacts = [(edge, .5, "0", 2) if edge else None for edge in sequence]
    with patch.object(module, "x11", None), patch.object(module, "time", clock), \
         patch.object(detector, "get_cursor_pos", return_value=(0, 30)), \
         patch.object(detector, "_get_triggered_edge_info", side_effect=contacts):
        detector._loop()
    return trigger.call_count


def test_double_touch_requires_two_distinct_visits():
    assert knocks(["left"] * 25) == 0
    assert knocks(["left"] * 3 + [None] + ["left"] * 3) == 1
    assert knocks(["left"] * 3 + [None] + ["right"] * 3) == 0
    assert knocks(["left"] * 3 + [None] * 16 + ["left"] * 3) == 0
