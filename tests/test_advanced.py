from unittest.mock import Mock, patch
from lunifier import edge_detector as module


def knocks(sequence, masks=None):
    trigger = Mock()
    detector = module.ScreenEdgeDetector(knock_enabled=True, hold_delay_ms=50,
                                         on_trigger_callback=trigger)
    detector._running = True
    clock = Mock()
    clock.time.side_effect = [100 + i * .07 for i in range(len(sequence))]
    clock.sleep.side_effect = lambda _: setattr(detector, "_running", clock.sleep.call_count < len(sequence))
    states = iter(masks or [0]*len(sequence))
    def pointer(*_):
        detector._pointer_mask = next(states)
        return 0, 30
    contacts = [(edge, .5, "0", 2) if edge else None for edge in sequence]
    with patch.object(module, "x11", None), patch.object(module, "time", clock), \
         patch.object(detector, "get_cursor_pos", side_effect=pointer), \
         patch.object(detector, "_get_triggered_edge_info", side_effect=contacts):
        detector._loop()
    return trigger.call_count


def test_double_touch_requires_two_distinct_visits():
    assert knocks(["left"] * 25) == 0
    assert knocks(["left"] * 3 + [None] + ["left"] * 5, [0]*4+[256]+[0]*4) == 0
    assert knocks(["left"] * 3 + [None] + ["left"] * 3) == 1
    assert knocks(["left"] * 3 + [None] + ["right"] * 3) == 0
    assert knocks(["left"] * 3 + [None] * 16 + ["left"] * 3) == 0


def test_solaar_requires_an_unambiguous_active_device():
    from lunifier.providers import Solaar
    engine = Mock()
    engine._switch_via_solaar.return_value = True
    backend = Solaar(engine)
    one = Mock(solaar_name="MX", is_active=True, ambiguous_alias=False)
    two = Mock(solaar_name="mx", is_active=True, ambiguous_alias=False)
    with patch.object(backend, "devices", return_value=[one, two]):
        backend.send(2)
        assert not backend.all_sent
        engine._switch_via_solaar.assert_not_called()
    with patch.object(backend, "devices", return_value=[one]):
        one.is_active = False
        backend.send(2)
        engine._switch_via_solaar.assert_not_called()
        one.is_active = True
        backend.send(2)
        engine._switch_via_solaar.assert_called_once_with(one, 2, 1)
        assert backend.all_sent
