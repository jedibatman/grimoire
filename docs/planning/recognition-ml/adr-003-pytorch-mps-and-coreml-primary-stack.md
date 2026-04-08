# ADR-003: PyTorch On MPS With Core ML Export Is The Primary Stack

- Status: Accepted
- Date: 2026-04-06

## Context

The primary development machine is an Apple M4 Pro Mac with 48 GB RAM. The
product goal is local-first training and native local inference, with a clear
path to Apple Neural Engine optimization. Grimoire already invokes recognition
through a command-based runtime adapter, so the serving implementation can
change without widening the Elixir boundary.

The planning decision is which stack becomes primary:

- PyTorch on MPS for training, then Core ML export for serving
- MLX as the primary end-to-end stack
- cross-platform server-first tooling from day one

## Decision

Use PyTorch on MPS as the primary research and training stack.

Export the selected serving model through `coremltools` to a Core ML
`mlprogram` package.

Serve the model through a thin native macOS runner that preserves the existing
CLI and JSON envelope.

Treat MLX as an optional Apple-native research branch after the PyTorch path
reaches parity.

## Consequences

- The project keeps access to the broadest standard computer-vision training
  ecosystem while still taking advantage of local Apple GPU acceleration.
- Core ML export remains in scope from the start, so the serving model is not
  selected in ignorance of Apple deployment constraints.
- The existing Elixir runtime adapter can keep using
  `GRIMOIRE_RECOGNITION_COMMAND`.
- Docker and Linux support may temporarily stay on the current matcher until a
  supported learned runner exists for those environments.

## Alternatives Considered

### MLX as the primary stack

Rejected as the default because it is narrower than the standard PyTorch CV
ecosystem and would increase migration risk for the first implementation.

### Cross-platform server-first stack

Rejected because it weakens the local-first Apple Silicon advantage and is not
required to produce the first trusted recognizer.

## Locked Decision

The primary stack is PyTorch on MPS for training and Core ML `mlprogram` for
native macOS serving. MLX is optional, not primary.
