### KAR-552: the managed-blocker scheduler tests run alone (2026-12-08)

`ManagedBlockerSchedulerTests.ManyBlockedTasksAllCompleteUnderALowCap` failed once in a full
xUnit run ("not every task got to run - blocked workers did not release their slots", after its
10 s timeout). On its own it passed every time, and 4 more full runs did not reproduce it.

**Cause, measured:** the test fails when ThreadPool threads are scarce. The scheduler under test
is fine.
- `LimitedConcurrencyLevelTaskScheduler`'s workers are ThreadPool threads, and each of the 8
  test tasks blocks one.
- xUnit runs other test classes in parallel, and some of them block pool threads too. The pool
  then adds threads only slowly.
- In a probe with 40 blocking pool items around the same scenario, **0 of 8** tasks had even
  started after 10 s (26 threads, 20 work items pending). All 8 blocked at 15.8 s, once the
  neighbours let go.

**Fix:**
- The class joins a new xUnit collection `threadpool` with `DisableParallelization`, so no
  other collection runs beside it. The `assimp` and `logtarget` collections use the same
  mechanism.
- On a timeout, the message now reports how many tasks blocked, the pool's thread count and
  its pending work items. A real starvation in the scheduler (the pool idle but tasks not
  starting) would show as such.
- No other test class uses the scheduler.
