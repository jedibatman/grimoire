## ADDED Requirements

### Requirement: Operations Test Check-In Waits Wake A Parked Check-In Loop
An operations integration test that waits on real time for a node's cluster check-in SHALL NOT depend on the fake clock having stood still between the check-in's clock read and the check-in loop's next sleep. The wait SHALL accept a check-in that read the fake clock no earlier than one second before the fake time at which the wait began. While the check-in stays stale for half a second of real time, the wait SHALL move the fake clock by one check-in interval, at most five times per wait, and keep waiting within the harness's real-time ceiling, so the fake clock stays inside the reconciler's liveness bound of the check-in it accepts.

#### Scenario: The clock jumps while a check-in is being written
- **WHEN** a worker's check-in has read the fake clock and is blocked writing its row, the test moves the fake clock a minute, and the row is then released
- **THEN** the check-in lands with the time it read before the jump, and the check-in wait still finishes with a later check-in instead of timing out at the real-time ceiling
