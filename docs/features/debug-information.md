# Debug information and allocation stacks

LLVMSharp builds the line tables as the emitter constructs the module. The
debug info builder creates a subprogram scope for each source method, and the
instruction builder attaches the current statement's source location as it
creates instructions.

Linked Windows builds write `<base>.pdb` alongside `<base>.exe`. Keep the two
files together and open the executable in a native Windows debugger. The PDB
maps emitted methods and instructions to C# source files and statement
locations for breakpoints and stepping. C# locals and parameters have no
debugger value metadata. Generated code such as cleanup may share a statement
location or have no source line.

Roslyn supplies file, line and column information to the bound tree. The
emitter writes LLVM line tables using CodeView for Windows and DWARF on other
targets. The LLVM C API puts those records in the object file. On
Windows, the linker creates the PDB from the CodeView object and the C
runtime's debug information.

Build the program with `--verify`, then run it with `ARC_LEAKS=1` to capture allocation stacks. In the
`cycle_strong` sample, both survivor entries show the call to `Link` from
`Main`.

```text
[arc] allocation stack: Program__Link__0 <- Program__Main__0
```

Each stack lists up to 16 active ArcSharp methods, innermost first. A trailing
` <- ...` indicates additional callers. The survivor's `site=` field gives the
allocation's file and line when available. The stack shows method names as
they appear in the generated IR, including generated methods, and reflects the
physical execution of async and iterator state machines.

With leak reporting enabled, the runtime links frames kept in each method's
stack storage and copies their names into the allocation registry. This
captures the allocating call path even after it returns and works with the
portable C runtime. It requires no debugger, PDB or native stack unwinder.
When no ArcSharp method frame was active, the report prints the survivor entry
alone.

The [verification harness](../verification.md) checks that Windows leak-check
builds produce a PDB and that both strong-cycle survivors report the
allocation stack.
