# Cancel superseded CI runs

A new push to a pull request cancels the previous `Verify samples` run for
that pull request. The new run still executes the full four-platform matrix.

## Why

The verification matrix takes tens of minutes. Without cancellation, a
second push left the old matrix running, occupied the same runner pool, and
made later jobs wait.

## Behaviour

The workflow concurrency group is the pull-request number. Release runs
called from a tag do not cancel each other. The checks inside a finished
run are unchanged.
