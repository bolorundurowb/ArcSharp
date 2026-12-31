using System.Runtime.InteropServices;
using System.Text;
using ArcSharp.Binding;
using ArcSharp.Syntax;
using LLVMSharp.Interop;

namespace ArcSharp.CodeGen;

public sealed partial class Emitter(BoundProgram program, string triple, LifetimeAnalysis lifetime, bool boundsChecks = true, bool library = false, bool verify = false)
{
    private readonly BoundProgram _program = program;
    private readonly string _triple = triple;
    private readonly bool _boundsChecks = boundsChecks;
    private readonly bool _library = library;
    private readonly bool _verify = verify;

    private readonly Dictionary<string, string> _siteOperands = [];

    private readonly List<string> _stmtTemps = [];
    // Struct temporaries live in allocas and need __drop, not arc_release.
    private readonly List<(TypeSymbol Type, string Addr)> _stmtStructTemps = [];
    private readonly Dictionary<BoundPatternInput, string> _patternInputs = [];
    private int _tmp, _lbl, _strId;

    // Exceptions. A thrown exception is the one reference stored in the global
    // @arc_exception. A call or runtime check that can fail is followed by a test
    // of it, and a pending exception branches to the unwind target of the
    // innermost open region, or to func.unwind when no region is open. The
    // branch first releases the statement temporaries that are live at that
    // point, so an unwind path performs the same releases as a normal exit.
    private sealed class Region
    {
        public required string Label;
        public bool Used;
        public BoundTry? Try;

        // Runs when control leaves the region by an exception, a return, or
        // normal completion. Null for a try block that only has catch clauses.
        public Action? Cleanup;
    }

    private readonly Stack<(string Break, string? Continue, int RegionDepth)> _branchTargets = [];
    private readonly List<Region> _regions = []; // open try and using statements, innermost last
    private readonly List<string> _hiddenSlots = []; // owned references released at func.exit
    private readonly List<string> _catchSlots = []; // the exception each enclosing catch block holds
    private readonly List<List<string>> _pinScopes = []; // pins of the calls being emitted
    private bool _funcUnwindUsed;
    private bool _terminated;
    private string _block = "entry";
    private MethodSymbol _curMethod = null!;
    private readonly Dictionary<int, string> _localSlot = [];
    private readonly Dictionary<TypeSymbol, string> _arrayElementIdentities = [];

    private string T() => "%t" + (_tmp++);
    private string L(string p) => p + (_lbl++);

    private void EnsureBlock()
    {
        if (_terminated)
        {
            var l = L("dead");
            Label(l);
        }
    }

    private void EmitProgram()
    {
        DefineStruct("%ManagedRef", "ptr", "ptr");
        DefineStruct("%ArcAllocFrame", "ptr", "ptr");
        DefineStruct("%ArcSlot", "i64", "i32", "i32", "ptr");
        DefineStruct("%TypeInfo", "ptr", "i64", "ptr", "ptr", "i64", "ptr", "i64", "ptr", "ptr", "i64", "ptr", "ptr");
        DefineStruct("%ArcReflection", "ptr", "ptr", "ptr", "i64", "ptr", "i64", "ptr", "ptr");
        DefineStruct("%ArcMember", "ptr", "ptr", "ptr", "i32");
        EmitRuntimeDecls();
        if (_program.Reflection != null)
        {
            EmitReflectionDeclarations();
        }

        foreach (var body in _program.MethodBodies)
        {
            Declare(body.Method.MangledName, ReturnAbiType(body.Method), MethodParameters(body.Method).Select(p => p.Type).ToArray());
        }

        foreach (var t in _program.Types)
        {
            foreach (var f in t.StaticFields)
            {
                DefineGlobal(f.MangledStatic, Type(f.Type.LlvmType), Value(f.Type.LlvmType, ZeroOf(f.Type)));
            }

            if (t.Kind is TypeKind.Class or TypeKind.Struct)
            {
                Global($"@{t.Name}__ti", Type("%TypeInfo"));
            }

            if (t.Kind == TypeKind.Class)
            {
                if (NeedsTeardown(t))
                {
                    Declare($"{t.Name}__deinit", "void", "ptr");
                }
                if (t.Finaliser != null)
                {
                    Declare($"{t.Name}__finalisers", "void", "ptr");
                }
            }
            else if (t.Kind == TypeKind.Struct)
            {
                Declare($"{t.Name}__copy", "void", "ptr", "ptr");
                if (NeedsTeardown(t))
                {
                    Declare($"{t.Name}__drop", "void", "ptr");
                }
            }
        }

        foreach (var t in _program.Types)
        {
            if (t.Kind == TypeKind.Class)
            {
                EmitTypeInfo(t);
            }
            else if (t.Kind == TypeKind.Struct)
            {
                EmitStructTypeInfo(t);
                EmitStructHelpers(t);
            }
        }

        foreach (var b in _program.MethodBodies)
        {
            EmitMethod(b);
        }

        if (_program.Reflection != null && _program.Entry?.Parameters.SingleOrDefault()?.Type.ElementType is { } argsElement)
        {
            ArrayElementIdentity(argsElement);
        }
        EmitReflectionMetadata();
    }

    private void EmitRuntimeDecls()
    {
        Declare("arc_alloc", "ptr", "ptr", "ptr");
        Declare("arc_alloc_frame_enter", "void", "ptr", "ptr");
        Declare("arc_alloc_frame_leave", "void", "ptr");
        Declare("arc_retain", "void", "ptr");
        Declare("arc_release", "void", "ptr");
        Declare("arc_assign_take", "void", "ptr", "ptr");
        Declare("arc_store_strong", "void", "ptr", "ptr");
        Declare("arc_store_weak", "void", "ptr", "ptr");
        Declare("arc_load_weak", "ptr", "ptr");
        Declare("arc_weakref_new", "ptr", "ptr", "ptr", "ptr");
        Declare("arc_weakref_try_get", "ptr", "ptr");
        Declare("arc_weakref_set", "void", "ptr", "ptr");
        Declare("arc_array_new", "ptr", "i64", "i32", "ptr", "ptr", "ptr");
        Declare("arc_array_require_exact_type", "void", "ptr", "ptr");
        Declare("arc_stack_array_size", "i64", "i64", "i64");
        Declare("arc_stack_array_init", "void", "ptr", "i64", "i64", "ptr");
        Declare("arc_array_slice_new", "ptr", "ptr", "i64", "ptr");
        DeclareFailureHelper("arc_bounds_check", "ptr", "i64");
        Declare("arc_array_store_check", "void", "ptr", "i64", "ptr");
        Declare("arc_str_lit", "ptr", "ptr", "i64", "ptr");
        Declare("arc_str_literal", "ptr", "ptr", "i64", "ptr");
        Declare("arc_str_length", "i64", "ptr");
        Declare("arc_str_concat", "ptr", "ptr", "ptr");
        Declare("arc_str_check_length", "i32", "i64");
        Declare("arc_str_copy_to_chars", "void", "ptr", "ptr", "i32");
        Declare("arc_str_from_chars", "ptr", "ptr", "i32");
        Declare("arc_str_equal", "i32", "ptr", "ptr");
        Declare("arc_str_hash", "i32", "ptr");
        Declare("arc_str_compare", "i32", "ptr", "ptr");
        Declare("arc_identity_hash", "i32", "ptr");
        Declare("arc_str_index", "i32", "ptr", "i32");
        Declare("arc_str_substring", "ptr", "ptr", "i32", "i32", "i32");
        Declare("arc_str_find", "i32", "ptr", "ptr", "i32");
        Declare("arc_str_find_char", "i32", "ptr", "i32");
        Declare("arc_str_trim", "ptr", "ptr");
        Declare("arc_str_replace", "ptr", "ptr", "ptr", "ptr");
        Declare("arc_str_replace_char", "ptr", "ptr", "i32", "i32");
        Declare("arc_str_newline", "ptr");
        Declare("arc_str_is_blank", "i32", "ptr");
        Declare("arc_str_align", "ptr", "ptr", "i32");
        Declare("arc_str_format_value", "ptr", "i64", "i32", "ptr");
        Declare("arc_str_composite", "ptr", "ptr", "ptr", "i64");
        Declare("arc_str_from_int", "ptr", "i64");
        Declare("arc_str_from_uint", "ptr", "i64");
        Declare("arc_str_from_char", "ptr", "i32");
        Declare("arc_str_from_bool", "ptr", "i32");
        Declare("arc_str_from_float", "ptr", "float");
        Declare("arc_str_from_double", "ptr", "double");
        Declare("arc_console_write", "void", "ptr", "i32");
        Declare("arc_console_error_write", "void", "ptr", "i32");
        Declare("arc_console_read_line", "ptr");
        Declare("arc_process_args", "ptr", "i32", "ptr", "ptr");
        Declare("arc_get_environment_variable", "ptr", "ptr");
        Declare("arc_str_compare_ex", "i32", "ptr", "ptr", "i32");
        Declare("arc_str_find_ex", "i32", "ptr", "ptr", "i32", "i32", "i32");
        Declare("arc_int_try_parse", "i32", "ptr", "i32", "i32", "ptr");
        Declare("arc_int_parse_status", "i32", "ptr", "i32", "i32", "ptr");
        Declare("arc_bool_try_parse", "i32", "ptr", "ptr");
        Declare("arc_float_try_parse", "i32", "ptr", "ptr");
        Declare("arc_double_try_parse", "i32", "ptr", "ptr");
        Declare("arc_dec_parse_status", "i32", "ptr", "ptr");
        Declare("arc_dec_round", "void", "ptr", "i32", "i32", "ptr");
        Declare("arc_dec_truncate", "void", "ptr", "ptr");
        Declare("arc_dec_floor", "void", "ptr", "ptr");
        Declare("arc_dec_ceiling", "void", "ptr", "ptr");
        Declare("arc_math_unary", "double", "i32", "double");
        Declare("arc_math_binary", "double", "i32", "double", "double");
        Declare("arc_math_round", "double", "double", "i32", "i32");
        Declare("arc_os_entropy64", "i64");
        Declare("arc_net_startup", "i32");
        Declare("arc_net_last_error", "i32");
        Declare("arc_net_resolve", "ptr", "ptr");
        Declare("arc_net_socket", "i64", "i32", "i32", "i32");
        Declare("arc_net_close", "i32", "i64");
        Declare("arc_net_bind", "i32", "i64", "i32", "ptr", "i32", "i32");
        Declare("arc_net_listen", "i32", "i64", "i32");
        Declare("arc_net_shutdown", "i32", "i64", "i32");
        Declare("arc_net_connect", "i32", "i64", "i32", "ptr", "i32", "i32");
        Declare("arc_net_accept", "i64", "i64");
        Declare("arc_net_send", "i32", "i64", "ptr", "i32", "i32");
        Declare("arc_net_recv", "i32", "i64", "ptr", "i32", "i32");
        Declare("arc_net_sendto", "i32", "i64", "ptr", "i32", "i32", "i32", "ptr", "i32", "i32");
        Declare("arc_net_recvfrom", "i32", "i64", "ptr", "i32", "i32");
        Declare("arc_net_getsockname", "i32", "i64");
        Declare("arc_net_getpeername", "i32", "i64");
        Declare("arc_net_last_family", "i32");
        Declare("arc_net_last_port", "i32");
        Declare("arc_net_last_scope", "i32");
        Declare("arc_net_last_address", "void", "ptr");
        Declare("arc_net_submit", "i64", "i64", "i32", "ptr", "i32", "i32", "i32", "ptr", "i32", "i32");
        Declare("arc_net_cancel", "void", "i64");
        Declare("arc_net_status", "i32", "i64");
        Declare("arc_net_finish", "i32", "i64", "ptr", "i32");
        Declare("arc_net_finish_text", "ptr", "i64");
        Declare("arc_net_finish_handle", "i64", "i64");
        Declare("arc_net_stop", "void");
        Declare("arc_tls_create", "i64", "i64", "ptr");
        Declare("arc_tls_destroy", "void", "i64");
        Declare("arc_io_submit", "i64", "i64", "ptr", "i32", "i32", "i32");
        Declare("arc_io_cancel", "void", "i64");
        Declare("arc_io_status", "i32", "i64");
        Declare("arc_io_finish", "i32", "i64", "ptr", "i32");
        Declare("arc_io_stop", "void");
        Declare("arc_io_last_error", "i32");
        Declare("arc_io_path_sep", "i32");
        Declare("arc_io_open", "i64", "ptr", "i32", "i32");
        Declare("arc_io_close", "i32", "i64");
        Declare("arc_io_read", "i32", "i64", "ptr", "i32", "i32");
        Declare("arc_io_write", "i32", "i64", "ptr", "i32", "i32");
        Declare("arc_io_seek", "i64", "i64", "i64", "i32");
        Declare("arc_io_length", "i64", "i64");
        Declare("arc_io_file_exists", "i32", "ptr");
        Declare("arc_io_dir_exists", "i32", "ptr");
        Declare("arc_io_dir_create", "i32", "ptr");
        Declare("arc_io_file_delete", "i32", "ptr");
        Declare("arc_io_dir_delete", "i32", "ptr");
        Declare("arc_io_dir_list", "ptr", "ptr", "i32", "ptr");
        Declare("arc_io_set_length", "i32", "i64", "i64");
        Declare("arc_io_same_file", "i32", "i64", "i64");
        Declare("arc_io_file_move", "i32", "ptr", "ptr", "i32");
        Declare("arc_io_dir_move", "i32", "ptr", "ptr");
        Declare("arc_io_cwd_get", "ptr");
        Declare("arc_io_cwd_set", "i32", "ptr");
        Declare("arc_io_temp_path", "ptr");
        Declare("arc_time_stopwatch_timestamp", "i64");
        Declare("arc_time_stopwatch_frequency", "i64");
        Declare("arc_time_utc_now_ticks", "i64");
        Declare("arc_publish", "void", "ptr");
        Declare("arc_is_shared", "i32", "ptr");
        Declare("arc_publish_if_shared", "void", "ptr", "ptr");
        Declare("arc_publish_struct_if_shared", "void", "ptr", "ptr", "ptr");
        Declare("arc_publish_static", "void", "ptr");
        Declare("arc_publish_static_struct", "void", "ptr", "ptr");
        Declare("arc_publish_all_roots", "void");
        Declare("arc_load_strong_container", "ptr", "ptr", "ptr");
        Declare("arc_load_strong_static", "ptr", "ptr");
        Declare("arc_assign_take_container", "void", "ptr", "ptr", "ptr");
        Declare("arc_assign_take_static", "void", "ptr", "ptr");
        Declare("arc_store_weak_container", "void", "ptr", "ptr", "ptr");
        Declare("arc_store_weak_static", "void", "ptr", "ptr");
        Declare("arc_shared_retain_count", "i64");
        Declare("arc_shared_release_count", "i64");
        Declare("arc_get_exception", "ptr");
        Declare("arc_set_exception", "void", "ptr");
        Declare("arc_worker_enqueue", "void", "ptr");
        Declare("arc_worker_shutdown", "void");
        Declare("arc_worker_pending_count", "i64");
        Declare("arc_sched_lock", "void");
        Declare("arc_sched_unlock", "void");
        Declare("arc_sched_wait", "void");
        Declare("arc_sched_now_ms", "i64");
        Declare("arc_sched_wait_ms", "void", "i64");
        Declare("arc_sched_notify_all", "void");
        Declare("arc_current_thread_id", "i64");
        Declare("arc_current_thread_id_i32", "i32");
        Declare("arc_atomic_add_i32", "i32", "ptr", "i32");
        Declare("arc_atomic_xchg_i32", "i32", "ptr", "i32");
        Declare("arc_atomic_cas_i32", "i32", "ptr", "i32", "i32");
        Declare("arc_atomic_add_i64", "i64", "ptr", "i64");
        Declare("arc_atomic_load_i64", "i64", "ptr");
        Declare("arc_atomic_xchg_i64", "i64", "ptr", "i64");
        Declare("arc_atomic_cas_i64", "i64", "ptr", "i64", "i64");
        Declare("arc_atomic_load_i32", "i32", "ptr");
        Declare("arc_atomic_store_i32", "void", "ptr", "i32");
        Declare("arc_atomic_store_i64", "void", "ptr", "i64");
        Declare("arc_atomic_load_ptr", "ptr", "ptr");
        Declare("arc_atomic_store_ptr", "void", "ptr", "ptr");
        Declare("arc_monitor_enter", "void", "ptr");
        Declare("arc_monitor_try_enter", "i32", "ptr", "i32");
        Declare("arc_monitor_exit", "i32", "ptr");
        Declare("arc_monitor_wait", "i32", "ptr");
        Declare("arc_monitor_wait_ms", "i32", "ptr", "i32");
        Declare("arc_monitor_pulse", "i32", "ptr");
        Declare("arc_console_write_int", "void", "i64", "i32");
        Declare("arc_console_write_uint", "void", "i64", "i32");
        Declare("arc_console_write_char", "void", "i32", "i32");
        Declare("arc_console_write_bool", "void", "i32", "i32");
        Declare("arc_console_write_float", "void", "float", "i32");
        Declare("arc_console_write_double", "void", "double", "i32");
        Declare("arc_console_newline", "void");
        Declare("arc_is_instance", "i32", "ptr", "ptr");
        Declare("arc_has_interface", "i32", "ptr", "i64");
        Declare("arc_suppress_finalize", "void", "ptr");
        Declare("arc_delegate_combine", "ptr", "ptr", "ptr");
        Declare("arc_delegate_remove", "ptr", "ptr", "ptr");
        Declare("arc_delegate_equal", "i32", "ptr", "ptr");
        Declare("arc_set_roots", "void", "ptr", "i64");
        if (_library && _program.Exports.Count > 0)
        {
            Declare("arc_library_begin", "i32", "i32");
            Declare("arc_library_end", "i32", "i32");
            Declare("arc_library_clear", "void", "ptr", "i64", "ptr", "i64");
        }
        Declare("arc_report", "void");
        Declare("arc_set_exception_types", "void", "ptr", "i64");
        Declare("arc_throw", "void", "ptr");
        Declare("arc_unhandled", "void");
        Declare("arc_finaliser_exception", "void", "ptr");
        DeclareFailureHelper("arc_null_check", "ptr");
        Declare("arc_cast_check", "void", "ptr", "ptr");
        DeclareFailureHelper("arc_div_check", "i64", "i64", "i32");
        DeclareFailureHelper("arc_overflow_check", "i32");
        Declare("arc_dec_set", "void", "ptr", "i64", "i64");
        Declare("arc_dec_add", "void", "ptr", "ptr", "ptr");
        Declare("arc_dec_sub", "void", "ptr", "ptr", "ptr");
        Declare("arc_dec_mul", "void", "ptr", "ptr", "ptr");
        Declare("arc_dec_div", "void", "ptr", "ptr", "ptr");
        Declare("arc_dec_rem", "void", "ptr", "ptr", "ptr");
        Declare("arc_dec_neg", "void", "ptr", "ptr");
        Declare("arc_dec_cmp", "i32", "ptr", "ptr");
        Declare("arc_dec_from_i64", "void", "i64", "ptr");
        Declare("arc_dec_from_u64", "void", "i64", "ptr");
        Declare("arc_dec_from_double", "void", "double", "ptr");
        Declare("arc_dec_to_i64", "i64", "ptr", "i64", "i64");
        Declare("arc_dec_to_u64", "i64", "ptr");
        Declare("arc_dec_to_double", "double", "ptr");
        Declare("arc_dec_to_str", "ptr", "ptr");
        Declare("llvm.trunc.f32", "float", "float");
        Declare("llvm.trunc.f64", "double", "double");
        // Exceptions use thread-local runtime helpers (arc_get_exception / arc_set_exception).
    }

    private static readonly string[] RuntimeExceptionTypes =
    [
        "System.NullReferenceException",
        "System.IndexOutOfRangeException",
        "System.InvalidCastException",
        "System.DivideByZeroException",
        "System.OverflowException",
        "System.ArrayTypeMismatchException",
        "System.ArgumentNullException",
        "System.ArgumentOutOfRangeException",
        "System.FormatException",
        "System.ArgumentException"
    ];

    private static string ZeroOf(TypeSymbol t) =>
        t.Kind == TypeKind.Struct ? "zeroinitializer" : t.IsReferenceType ? "null" : IsFloatType(t) ? "0.0" : "0";

    private static bool IsFloatType(TypeSymbol t) => t.LlvmType is "float" or "double";

    private string EmitTypeName(TypeSymbol type) => DefineUtf8($"@{type.Name}__name", type.ToString());

    // ArcSlot kinds are shared with the runtime. Weak fields do not own their targets.
    private string EmitSlots(TypeSymbol type, out int count)
    {
        var entries = new List<LLVMValueRef>();
        foreach (var field in type.InstanceFields)
        {
            if (field.IsWeak)
            {
                entries.Add(RecordConstant("%ArcSlot", $"{field.ByteOffset}", "3", "0", "null"));
                continue;
            }

            if (field.IsManagedReference)
            {
                entries.Add(RecordConstant("%ArcSlot", $"{field.ByteOffset + 8}", "1", "0", "null"));
            }
            else if (field.Type.Kind == TypeKind.Struct)
            {
                entries.Add(RecordConstant("%ArcSlot", $"{field.ByteOffset}", "2", "0", $"@{field.Type.Name}__ti"));
            }
            else if (field.Type.IsReferenceType)
            {
                entries.Add(RecordConstant("%ArcSlot", $"{field.ByteOffset}", "1",
                    type.IsLocalFunctionEnvironment ? "1" : "0", "null"));
            }
        }

        count = entries.Count;
        return EmitConstantTable($"@{type.Name}__slots", "%ArcSlot", entries);
    }

    private static bool NeedsTeardown(TypeSymbol type) =>
        type.InstanceFields.Any(field => field.IsManagedReference || field.IsWeak ||
            field.Type.IsReferenceType || (field.Type.Kind == TypeKind.Struct && NeedsTeardown(field.Type)));

    private void DropStruct(TypeSymbol type, string address)
    {
        if (NeedsTeardown(type))
        {
            Call($"{type.Name}__drop", [new("ptr", address)]);
        }
    }

    private void EmitStructTypeInfo(TypeSymbol t)
    {
        var name = EmitTypeName(t);
        var slots = EmitSlots(t, out var count);
        DefineRecord($"@{t.Name}__ti", "%TypeInfo", false, true,
            name, $"{t.HeapSize}", NeedsTeardown(t) ? $"@{t.Name}__drop" : "null", "null", "0", "null", "0", "null",
            slots, $"{count}", "null", ReflectionDescriptor(t));
    }

    private string AllocationSiteOperand(string site) => _verify ? SiteOperand(site) : "null";

    private string SiteOperand(string site)
    {
        if (string.IsNullOrEmpty(site))
        {
            return "null";
        }

        if (!_siteOperands.TryGetValue(site, out var operand))
        {
            operand = DefineUtf8($"@.site.{_siteOperands.Count}", site);
            _siteOperands.Add(site, operand);
        }

        return operand;
    }

    private void EmitTypeInfo(TypeSymbol t)
    {
        var name = EmitTypeName(t);
        var vtable = t.Vtable
            .Select(m => Value("ptr", m.IsAbstract ? "null" : $"@{m.MangledName}"))
            .ToArray();
        var vt = EmitConstantTable($"@{t.Name}__vtable", "ptr", vtable);

        var hasSelectors = t.InterfaceMembership.Count != 0 || t.InterfaceImpl.Values.Any(method => !method.IsAbstract);
        var itable = new LLVMValueRef[hasSelectors ? _program.InterfaceSelectorCount : 0];
        for (var selector = 0; selector < itable.Length; selector++)
        {
            var target = t.InterfaceImpl.TryGetValue(selector, out var method) && !method.IsAbstract
                ? $"@{method.MangledName}"
                : t.InterfaceMembership.Contains(selector) ? $"@{t.Name}__ti" : "null";
            itable[selector] = Value("ptr", target);
        }

        var it = EmitConstantTable($"@{t.Name}__itable", "ptr", itable);
        var slots = EmitSlots(t, out var slotCount);
        var chainOwner = NearestFinaliser(t);
        DefineRecord($"@{t.Name}__ti", "%TypeInfo", false, true,
            name, $"{t.HeapSize}", NeedsTeardown(t) ? $"@{t.Name}__deinit" : "null", vt, $"{vtable.Length}", it, $"{itable.Length}",
            t.BaseType != null ? $"@{t.BaseType.Name}__ti" : "null",
            slots, $"{slotCount}", chainOwner != null ? $"@{chainOwner.Name}__finalisers" : "null", ReflectionDescriptor(t));

        if (t.Finaliser != null)
        {
            EmitFinaliserChain(t);
        }

        if (!NeedsTeardown(t))
        {
            return;
        }

        BeginFunction($"{t.Name}__deinit", [new("ptr", "%self")]);
        foreach (var field in t.InstanceFields)
        {
            EmitFieldTeardown("%self", field);
        }

        Return();
        EndFunction();
    }

    private static TypeSymbol? NearestFinaliser(TypeSymbol? type)
    {
        while (type != null && type.Finaliser == null)
        {
            type = type.BaseType;
        }

        return type;
    }

    // The runtime calls one function per object, so each class that declares a
    // finaliser gets a function that runs its own body and then the nearest
    // inherited one. That is the derived-before-base order the contract gives.
    // The runtime runs it before __deinit releases any field, so a finaliser
    // can still use its children.
    private void EmitFinaliserChain(TypeSymbol t)
    {
        BeginFunction($"{t.Name}__finalisers", [new("ptr", "%self")]);
        // A finaliser that throws is reported and cleared before the next one
        // runs, so the inherited finaliser never starts with an exception in flight.
        Call(t.Finaliser!.MangledName, [new("ptr", "%self")]);
        Call("arc_finaliser_exception", [new("ptr", "%self")]);
        var inherited = NearestFinaliser(t.BaseType);
        if (inherited != null)
        {
            Call($"{inherited.Name}__finalisers", [new("ptr", "%self")]);
        }

        Return();
        EndFunction();
    }

    // Teardown of one field inside a generated function: reference fields are
    // released, weak fields zeroed, struct fields dropped recursively.
    private void EmitFieldTeardown(string selfPtr, FieldSymbol f)
    {
        var slot = FieldAddr(selfPtr, f.Owner, f);
        if (f.Type.Kind == TypeKind.Struct)
        {
            DropStruct(f.Type, slot);
            return;
        }

        if (!f.Type.IsReferenceType)
        {
            return;
        }

        if (f.IsWeak)
        {
            Call("arc_store_weak", [new("ptr", slot), new("ptr", "null")]);
            return;
        }

        Call("arc_release", [new("ptr", Load("ptr", slot))]);
    }

    // Per-struct helpers. __copy gives value semantics: value fields are
    // copied byte-wise, each strong reference field is stored with
    // arc_store_strong (retains the new value, releases the old one), weak
    // fields with arc_store_weak, and nested struct fields copy recursively.
    // __drop releases the reference fields of a struct value whose storage is
    // about to be reused or abandoned. Neither ever frees the struct itself:
    // structs are inline values in locals, fields, or parameters.
    private void EmitStructHelpers(TypeSymbol t)
    {
        BeginFunction($"{t.Name}__copy", [new("ptr", "%dst"), new("ptr", "%src")]);
        foreach (var f in t.InstanceFields)
        {
            var dst = FieldAddr("%dst", t, f);
            var src = FieldAddr("%src", t, f);
            if (f.IsManagedReference)
            {
                var reference = Load("%ManagedRef", src);
                var address = Extract("%ManagedRef", reference, 0);
                var owner = Extract("%ManagedRef", reference, 1);
                var addressSlot = Gep("%ManagedRef", dst, [new("i32", 0), new("i32", 0)]);
                var ownerSlot = Gep("%ManagedRef", dst, [new("i32", 0), new("i32", 1)]);
                Store("ptr", address, addressSlot);
                Call("arc_store_strong", [new("ptr", ownerSlot), new("ptr", owner)]);
                continue;
            }

            switch (f.Type.Kind)
            {
                case TypeKind.Struct:
                    Call($"{f.Type.Name}__copy", [new("ptr", dst), new("ptr", src)]);
                    break;
                case TypeKind.Primitive or TypeKind.Enum when !f.IsWeak:
                {
                    var value = Load(f.Type.LlvmType, src);
                    Store(f.Type.LlvmType, value, dst);
                    break;
                }
                default:
                {
                    var value = Load("ptr", src);
                    Call(f.IsWeak ? "arc_store_weak" : "arc_store_strong", [new("ptr", dst), new("ptr", value)]);
                    break;
                }
            }
        }

        Return();
        EndFunction();

        if (!NeedsTeardown(t))
        {
            return;
        }

        BeginFunction($"{t.Name}__drop", [new("ptr", "%p")]);
        var missing = Compare(LLVMIntPredicate.LLVMIntEQ, "ptr", "%p", "null");
        Branch(missing, "exit", "drop");
        Label("drop");
        foreach (var f in t.InstanceFields)
        {
            var slot = FieldAddr("%p", t, f);
            if (f.IsManagedReference)
            {
                var reference = Load("%ManagedRef", slot);
                Call("arc_release", [new("ptr", Extract("%ManagedRef", reference, 1))]);
            }
            else if (f.Type.Kind == TypeKind.Struct)
            {
                DropStruct(f.Type, slot);
            }
            else if (f.IsWeak)
            {
                Call("arc_store_weak", [new("ptr", slot), new("ptr", "null")]);
            }
            else if (f.Type.IsReferenceType)
            {
                Call("arc_release", [new("ptr", Load("ptr", slot))]);
            }
        }

        Jump("exit");
        Label("exit");
        Return();
        EndFunction();
    }

    private static Argument[] MethodParameters(MethodSymbol method)
    {
        var parameters = new List<Argument>();
        if (!method.IsStatic)
        {
            parameters.Add(new("ptr", "%this"));
        }

        foreach (var parameter in method.Parameters)
        {
            parameters.Add(new(ParameterAbiType(parameter), $"%a{parameter.Index}"));
            if (parameter.RefKind != RefKind.None)
            {
                parameters.Add(new("ptr", $"%a{parameter.Index}.owner"));
            }
        }

        if (method.ReturnType.Kind == TypeKind.Struct && !method.ReturnsManagedReference)
        {
            parameters.Add(new("ptr", "%struct.result"));
        }

        return parameters.ToArray();
    }

    private static string ParameterAbiType(ParamSymbol parameter) =>
        parameter.RefKind != RefKind.None || parameter.Type.Kind == TypeKind.Struct
            ? "ptr"
            : parameter.Type.LlvmType;

    private static string ReturnAbiType(MethodSymbol method) =>
        method.ReturnsManagedReference ? "%ManagedRef"
        : method.ReturnType.Kind == TypeKind.Struct ? "void" : method.ReturnType.LlvmType;

    private void EmitMethod(BoundMethodBody b)
    {
        var argumentOwners = lifetime.ArgumentOwners(b).ToHashSet();
        _curMethod = b.Method;
        _stmtTemps.Clear();
        _stmtStructTemps.Clear();
        _regions.Clear();
        _hiddenSlots.Clear();
        _catchSlots.Clear();
        _pinScopes.Clear();
        _funcUnwindUsed = false;
        _localSlot.Clear();
        _tmp = 0;
        _lbl = 0;
        _terminated = false;
        _block = "entry";

        var m = b.Method;
        BeginFunction(m.MangledName, MethodParameters(m), prologue: true);
        BeginMethodDebug(b);
        if (_verify)
        {
            Name("%alloc.frame", EntryAlloca("%ArcAllocFrame"));
            EntryCall("arc_alloc_frame_enter", [new("ptr", "%alloc.frame"), new("ptr", SiteOperand(m.MangledName))]);
        }

        if (!m.IsStatic)
        {
            if (m.Owner.Kind == TypeKind.Struct)
            {
                // Struct methods borrow their instance; this is a pointer to
                // the caller's storage, never a +1 reference.
                Name("%this.addr", EntryAlloca("ptr"));
                EntryStore("ptr", "%this", "%this.addr");
            }
            else
            {
                Name("%this.addr", EntryAlloca("ptr"));
                EntryStore("ptr", "%this", "%this.addr");
            }
        }

        foreach (var p in m.Parameters)
        {
            if (p.RefKind != RefKind.None)
            {
                Name($"%arg{p.Index}", EntryAlloca("ptr"));
                EntryStore("ptr", $"%a{p.Index}", $"%arg{p.Index}");
            }
            else if (p.Type.Kind != TypeKind.Struct)
            {
                Name($"%arg{p.Index}", EntryAlloca(p.Type.LlvmType));
                EntryStore(p.Type.LlvmType, $"%a{p.Index}", $"%arg{p.Index}");
            }
        }

        foreach (var loc in b.AllLocals)
        {
            var slot = $"%loc{loc.Id}";
            _localSlot[loc.Id] = slot;
            if (loc.ManagedOwner != null)
            {
                Name(slot, EntryAlloca("ptr"));
                continue;
            }

            Name(slot, EntryAlloca(loc.Type.LlvmType));
            if (loc.Type.Kind == TypeKind.Struct && loc.Type.InstanceFields.Count > 0)
            {
                // Struct storage must start zeroed so a first drop sees null
                // reference fields; re-declaration drops the previous value.
                EntryStore(loc.Type.LlvmType, "zeroinitializer", slot);
            }
            else if (loc.Type.IsReferenceType)
            {
                EntryStore("ptr", "null", slot);
            }
        }

        foreach (var owner in argumentOwners)
        {
            Name($"%moved.arg{owner.Id}", EntryAlloca("ptr"));
            EntryStore("ptr", "null", $"%moved.arg{owner.Id}");
        }

        var returnType = ReturnAbiType(m);
        var isVoid = returnType == "void";
        if (!isVoid)
        {
            Name("%retval", EntryAlloca(returnType));
            if (m.ReturnsManagedReference || m.ReturnType.IsReferenceType)
            {
                EntryStore(returnType, "zeroinitializer", "%retval");
            }
        }

        var staticInitialiser = m == m.Owner.StaticFieldInitialiser;
        var explicitInitialiser = staticInitialiser && m.Owner.HasExplicitStaticConstructor;
        if (staticInitialiser)
        {
            if (explicitInitialiser)
            {
                EmitCachedTypeFailure(m);
            }

            var guard = $"@{m.MangledName}.started";
            DefineGlobal(guard, Type("i1"), Value("i1", "false"), isPrivate: true);
            var started = Load("i1", guard);
            Branch(started, "func.exit", "field.init");
            Label("field.init");
            // Recursive access sees fields that have already been initialised.
            Store("i1", "true", guard);
        }
        else if (m.Owner.HasExplicitStaticConstructor
            && (m.IsStatic || m.IsConstructor || m.Owner.Kind == TypeKind.Struct))
        {
            EmitTypeInitialiserCall(m.Owner);
        }

        EmitStmt(b.Body);

        if (!_terminated)
        {
            if (!isVoid && !m.ReturnsManagedReference)
            {
                StoreRet(DefaultVal(m.ReturnType), m.ReturnType);
            }
        }

        Jump("func.exit");

        if (_funcUnwindUsed)
        {
            // An exception that no region in this method handles. Locals and
            // hidden slots are released at func.exit as on a normal return. A
            // return statement stores %retval only after its cleanups have
            // run, so nothing is left in it here.
            Label("func.unwind");
            if (explicitInitialiser)
            {
                EmitTypeFailure(m);
            }

            Jump("func.exit");
        }

        Label("func.exit");
        foreach (var loc in b.AllLocals)
        {
            if (loc.ManagedOwner != null)
            {
                continue;
            }

            if (loc.Type.IsReferenceType)
            {
                var v = Load("ptr", $"%loc{loc.Id}");
                if (argumentOwners.Contains(loc))
                {
                    // Earlier exits still own the value in the original slot.
                    var moved = Load("ptr", $"%moved.arg{loc.Id}");
                    var empty = Compare(LLVMIntPredicate.LLVMIntEQ, "ptr", v, "null");
                    v = Select(empty, "ptr", moved, v);
                }

                Call("arc_release", [new("ptr", v)]);
            }
            else if (loc.Type.Kind == TypeKind.Struct)
            {
                DropStruct(loc.Type, $"%loc{loc.Id}");
            }
        }

        foreach (var slot in _hiddenSlots)
        {
            var held = Load("ptr", slot);
            Call("arc_release", [new("ptr", held)]);
        }

        if (_verify)
        {
            Call("arc_alloc_frame_leave", [new("ptr", "%alloc.frame")]);
        }
        if (isVoid)
        {
            Return();
        }
        else
        {
            var r = Load(returnType, "%retval");
            Return(returnType, r);
        }

        EndFunction();
    }

    private static string DefaultVal(TypeSymbol t) =>
        t.Kind == TypeKind.Struct ? "zeroinitializer" : t.IsReferenceType ? "null" : IsFloatType(t) ? "0.0" : "0";

    // LLVM reads a decimal floating-point constant only when it has a point, and rejects 1E-05.
    // The hexadecimal form of the IEEE bits is exact and also covers NaN and infinity.
    private static string FormatFloatConstant(double value) =>
        "0x" + BitConverter.DoubleToInt64Bits(value).ToString("X16");

    private void StoreRet(string val, TypeSymbol t) => Store(t.LlvmType, val, "%retval");

    private void EmitStmt(BoundStmt s)
    {
        var previous = _builder.CurrentDebugLocation2;
        if (_debugFile.Length > 0 && s.Source is { } source)
        {
            _builder.CurrentDebugLocation2 = DebugStatementLocation(source);
        }

        EmitStatement(s);
        _builder.CurrentDebugLocation2 = previous;
    }

    private void EmitStatement(BoundStmt s)
    {
        switch (s)
        {
            case BoundBlock b:
                foreach (var x in b.Statements)
                {
                    EmitStmt(x);
                }

                break;
            case BoundLocalDecl d: EmitLocalDecl(d); break;
            case BoundExprStmt e: EmitExprStmt(e); break;
            case BoundIf i: EmitIf(i); break;
            case BoundWhile w: EmitWhile(w); break;
            case BoundFor f: EmitFor(f); break;
            case BoundSwitch selection: EmitSwitch(selection); break;
            case BoundBranch branch: EmitBranch(branch); break;
            case BoundReturn r: EmitReturn(r); break;
            case BoundLabel label: EmitLabel(label); break;
            case BoundGoto jump:
                if (jump.LeaveTry != null)
                {
                    var depth = _regions.FindIndex(region => region.Try == jump.LeaveTry);
                    if (depth < 0)
                    {
                        throw new InvalidOperationException("An async cleanup jump has no enclosing try.");
                    }

                    EmitRegionCleanups(depth);
                }

                if (!_terminated)
                {
                    Jump(UserLabel(jump.Name));
                }

                break;
            case BoundUsing u: EmitUsing(u); break;
            case BoundTry t: EmitTry(t); break;
            case BoundThrow th: EmitThrow(th); break;
        }
    }

    private void EmitLocalDecl(BoundLocalDecl d)
    {
        if (d.Symbol.ManagedOwner is { } owner && d.Initializer is { } target)
        {
            var pins = BeginPins();
            var tempMark = _stmtTemps.Count;
            var structMark = _stmtStructTemps.Count;
            var address = EmitManagedAddress(target, pins, allowCovariant: d.Symbol.IsReadOnlyAlias);
            Store("ptr", address, _localSlot[d.Symbol.Id]);

            var pinnedOwner = pins.Count == 0 ? "null" : pins[0];
            Call("arc_assign_take", [new("ptr", _localSlot[owner.Id]), new("ptr", pinnedOwner)]);
            pins.Clear();
            EndPins(pins);
            ReleaseTemps(tempMark);
            ReleaseStructTemps(structMark);
            return;
        }

        if (d.Symbol.Type.Kind == TypeKind.Struct)
        {
            EmitStructLocalDecl(d);
            return;
        }

        if (d.Initializer == null)
        {
            return;
        }

        var mark = _stmtTemps.Count;
        var smark = _stmtStructTemps.Count;
        var v = EmitR(d.Initializer);
        var slot = _localSlot[d.Symbol.Id];
        if (d.Symbol.Type.IsReferenceType)
        {
            Call("arc_assign_take", [new("ptr", slot), new("ptr", v)]);
        }
        else
        {
            Store(d.Symbol.Type.LlvmType, v, slot);
        }

        ReleaseTemps(mark);
        ReleaseStructTemps(smark);
    }

    private void EmitStructLocalDecl(BoundLocalDecl d)
    {
        var ty = d.Symbol.Type.LlvmType;
        var slot = _localSlot[d.Symbol.Id];
        var fresh = d.Initializer is BoundNewObject;

        // Re-declaration inside a loop must drop the previous value before
        // the storage is reused; the first drop sees the zeroed storage.
        if (d.Symbol.Type.InstanceFields.Count > 0)
        {
            DropStruct(d.Symbol.Type, slot);
            Store(ty, "zeroinitializer", slot);
        }

        if (!fresh)
        {
            if (d.Initializer == null)
            {
                return;
            }

            var mark = _stmtTemps.Count;
            var smark = _stmtStructTemps.Count;
            var src = EmitR(d.Initializer);
            Call($"{d.Symbol.Type.Name}__copy", [new("ptr", slot), new("ptr", src)]);
            ReleaseTemps(mark);
            ReleaseStructTemps(smark);
            return;
        }

        // Construct directly into the slot: no temporary struct, no copy.
        var n = (BoundNewObject)d.Initializer!;
        var cmark = _stmtTemps.Count;
        var structMark = _stmtStructTemps.Count;
        if (n.Ctor != null)
        {
            var pins = BeginPins();
            var (argVals, _, copies) = EmitArguments(n.Arguments, n.Ctor.Parameters, pins);
            Argument[] args = [new("ptr", slot), ..argVals];
            Call(n.Ctor.MangledName, args);
            EmitPendingCheck();
            ReleaseArgumentCopies(copies);
            EndPins(pins);
        }

        ReleaseTemps(cmark);
        ReleaseStructTemps(structMark);
    }

    private void EmitExprStmt(BoundExprStmt e)
    {
        var mark = _stmtTemps.Count;
        var smark = _stmtStructTemps.Count;
        if (e.Expression.Type.Kind == TypeKind.Struct)
        {
            // A discarded struct expression can still have effects: a
            // constructor runs, an assignment writes through a field or ref
            // parameter. Emit it, then drop any temporary it created.
            EmitR(e.Expression);
            ReleaseTemps(mark);
            ReleaseStructTemps(smark);
            return;
        }

        // A direct local owns the incoming +1 until its next write or exit.
        // There is no separate consumer for a discarded assignment result.
        if (e.Expression is BoundAssign { RebindsReference: false, Type.IsReferenceType: true,
            Target: BoundLocal { Symbol.ManagedOwner: null } local } assignment)
        {
            var value = EmitR(assignment.Value);
            Call("arc_assign_take", [new("ptr", _localSlot[local.Symbol.Id]), new("ptr", value)]);
            ReleaseTemps(mark);
            ReleaseStructTemps(smark);
            return;
        }

        var v = EmitR(e.Expression);
        if (e.Expression.Type.IsReferenceType)
        {
            _stmtTemps.Add(v);
        }

        ReleaseTemps(mark);
        ReleaseStructTemps(smark);
    }

    private void EmitIf(BoundIf s)
    {
        var mark = _stmtTemps.Count;
        var smark = _stmtStructTemps.Count;
        var c = EmitR(s.Condition);
        ReleaseTemps(mark);
        ReleaseStructTemps(smark);
        string thenL = L("then"), endL = L("endif");
        var elseL = s.Else != null ? L("else") : endL;
        Branch(c, thenL, elseL);
        Label(thenL);
        EmitStmt(s.Then);
        if (!_terminated)
        {
            Jump(endL);
        }

        if (s.Else != null)
        {
            Label(elseL);
            EmitStmt(s.Else);
            if (!_terminated)
            {
                Jump(endL);
            }
        }

        Label(endL);
    }

    private void EmitWhile(BoundWhile s)
    {
        string condL = L("while.cond"), bodyL = L("while.body"), endL = L("while.end");
        Jump(s.ConditionIsTop ? condL : bodyL);
        Label(condL);
        if (s.ConditionPrelude != null)
        {
            EmitStmt(s.ConditionPrelude);
        }

        var mark = _stmtTemps.Count;
        var smark = _stmtStructTemps.Count;
        var c = EmitR(s.Condition);
        ReleaseTemps(mark);
        ReleaseStructTemps(smark);
        Branch(c, $"{bodyL}", $"{endL}");
        EmitLoopBody(s.Body, bodyL, condL, endL);

        Label(endL);
    }

    private void EmitFor(BoundFor s)
    {
        if (s.Init != null)
        {
            EmitStmt(s.Init);
        }

        string condL = L("for.cond"), bodyL = L("for.body"), stepL = L("for.step"), endL = L("for.end");
        Jump(condL);
        Label(condL);
        if (s.Condition != null)
        {
            if (s.ConditionPrelude != null)
            {
                EmitStmt(s.ConditionPrelude);
            }

            var mark = _stmtTemps.Count;
            var smark = _stmtStructTemps.Count;
            var c = EmitR(s.Condition);
            ReleaseTemps(mark);
            ReleaseStructTemps(smark);
            Branch(c, $"{bodyL}", $"{endL}");
        }
        else
        {
            Jump(bodyL);
        }

        EmitLoopBody(s.Body, bodyL, stepL, endL);

        Label(stepL);
        if (s.Update != null)
        {
            if (s.UpdatePrelude != null)
            {
                EmitStmt(s.UpdatePrelude);
            }

            EmitExprStmt(new BoundExprStmt { Expression = s.Update });
        }

        Jump(condL);
        Label(endL);
    }

    private void EmitSwitch(BoundSwitch selection)
    {
        var labels = selection.Sections.Select(_ => L("switch.case")).ToArray();
        var end = L("switch.end");
        var noMatch = L("switch.nomatch");
        var mark = _stmtTemps.Count;
        var structMark = _stmtStructTemps.Count;
        _patternInputs.Add(selection.Input, CapturePatternInput(selection.Value));
        var inputMark = _stmtTemps.Count;
        var inputStructMark = _stmtStructTemps.Count;
        for (var i = 0; i < selection.Sections.Count; i++)
        {
            foreach (var test in selection.Sections[i].Tests)
            {
                var matched = EmitR(test);
                ReleaseTemps(inputMark);
                ReleaseStructTemps(inputStructMark);
                var next = L("switch.next");
                Branch(matched, $"{labels[i]}", next);
                Label(next);
            }
        }

        var fallback = selection.Sections.FindIndex(section => section.IsDefault);
        Jump(fallback >= 0 ? labels[fallback] : noMatch);
        _patternInputs.Remove(selection.Input);

        var references = _stmtTemps.GetRange(mark, inputMark - mark);
        var values = _stmtStructTemps.GetRange(structMark, inputStructMark - structMark);
        _stmtTemps.RemoveRange(mark, references.Count);
        _stmtStructTemps.RemoveRange(structMark, values.Count);
        void DropInput()
        {
            for (var i = references.Count - 1; i >= 0; i--)
            {
                Call("arc_release", [new("ptr", references[i])]);
            }

            for (var i = values.Count - 1; i >= 0; i--)
            {
                var (type, address) = values[i];
                DropStruct(type, address);
            }
        }

        _branchTargets.Push((end, null, _regions.Count));
        for (var i = 0; i < labels.Length; i++)
        {
            Label(labels[i]);
            DropInput();
            EmitStmt(selection.Sections[i].Body);
            if (!_terminated)
            {
                Jump(end);
            }
        }

        _branchTargets.Pop();
        if (fallback < 0)
        {
            Label(noMatch);
            DropInput();
            Jump(end);
        }

        Label(end);
    }

    private void EmitBranch(BoundBranch branch)
    {
        var target = branch.IsContinue
            ? _branchTargets.First(candidate => candidate.Continue != null)
            : _branchTargets.Peek();
        EmitRegionCleanups(target.RegionDepth);
        if (!_terminated)
        {
            Jump(branch.IsContinue ? target.Continue! : target.Break);
        }
    }

    private void EmitLoopBody(BoundStmt body, string bodyLabel, string continueLabel, string breakLabel)
    {
        Label(bodyLabel);
        _branchTargets.Push((breakLabel, continueLabel, _regions.Count));
        EmitStmt(body);
        _branchTargets.Pop();
        if (!_terminated)
        {
            Jump(continueLabel);
        }
    }

    private void EmitReturn(BoundReturn r)
    {
        var mark = _stmtTemps.Count;
        var smark = _stmtStructTemps.Count;

        var type = _curMethod.ReturnType;
        string? reference = null;
        Action? abandonReturn = null;
        string? managedReference = null;
        if (_curMethod.ReturnsManagedReference && r.Value is { } target)
        {
            var pins = BeginPins();
            var address = EmitManagedAddress(target, pins, allowCovariant: _curMethod.ReturnsReadOnlyReference);
            var owner = pins.Count == 0 ? "null" : pins[0];
            var rawAddress = address;
            var pair = Insert("%ManagedRef", "zeroinitializer", new("ptr", rawAddress), 0);
            managedReference = Insert("%ManagedRef", pair, new("ptr", owner), 1);
            pins.Clear();
            EndPins(pins);
            abandonReturn = () => Call("arc_release", [new("ptr", owner)]);
        }
        else if (r.Value != null)
        {
            var v = EmitR(r.Value);
            if (type.Kind == TypeKind.Struct)
            {
                CopyStruct(type, "%struct.result", v);
                abandonReturn = () =>
                {
                    DropStruct(type, "%struct.result");
                    Store(type.LlvmType, "zeroinitializer", "%struct.result");
                };
            }
            else if (type.IsReferenceType)
            {
                reference = v;
                abandonReturn = () => Call("arc_release", [new("ptr", v)]);
            }
            else
            {
                StoreRet(v, type);
            }
        }

        ReleaseTemps(mark);
        ReleaseStructTemps(smark);
        if (!r.SkipCleanups)
        {
            EmitRegionCleanups(0, abandonReturn);
        }

        if (_terminated)
        {
            return;
        }

        if (managedReference != null)
        {
            Store("%ManagedRef", managedReference, "%retval");
        }
        else if (reference != null)
        {
            StoreRet(reference, type);
        }

        Jump("func.exit");
    }

    // The prefix keeps a label named by the bound tree apart from the labels the
    // emitter numbers itself.
    private static string UserLabel(string name) => "user." + name;

    private void EmitLabel(BoundLabel label)
    {
        if (!_terminated)
        {
            Jump(UserLabel(label.Name));
        }

        Label(UserLabel(label.Name));
    }

    // Regions still open run their cleanup on the way out, innermost first,
    // mirroring how C# finally blocks run before control leaves. While one
    // cleanup is emitted, the regions it was inside are closed, so an exception
    // it throws goes to the enclosing handler.
    private void EmitRegionCleanups(int depth, Action? abandonReturn = null)
    {
        for (var i = _regions.Count - 1; i >= depth && !_terminated; i--)
        {
            var region = _regions[i];
            if (region.Cleanup == null)
            {
                continue;
            }

            var closed = _regions.GetRange(i, _regions.Count - i);
            _regions.RemoveRange(i, _regions.Count - i);
            if (abandonReturn == null)
            {
                region.Cleanup();
            }
            else
            {
                // Intercept only exceptions that escape this cleanup. Each
                // cleanup has its own enclosing unwind target.
                var failure = new Region { Label = L("return.abandoned") };
                _regions.Add(failure);
                region.Cleanup();
                _regions.RemoveAt(_regions.Count - 1);
                if (failure.Used)
                {
                    var resume = _terminated ? null : L("return.resume");
                    if (resume != null)
                    {
                        Jump(resume);
                    }

                    Label(failure.Label);
                    abandonReturn();
                    Jump(UnwindTarget());
                    if (resume != null)
                    {
                        Label(resume);
                    }
                }
            }
            _regions.AddRange(closed);
        }
    }

    private string NewHiddenSlot()
    {
        var slot = $"%hidden{_hiddenSlots.Count}";
        Name(slot, EntryAlloca("ptr"));
        EntryStore("ptr", "null", slot);
        _hiddenSlots.Add(slot);
        return slot;
    }

    private string UnwindTarget()
    {
        if (_regions.Count == 0)
        {
            _funcUnwindUsed = true;
            return "func.unwind";
        }

        var region = _regions[^1];
        region.Used = true;
        return region.Label;
    }

    // Tests the pending exception after a call or runtime check. The branch to
    // the unwind target first releases everything the statement still owns.
    // 'extra' lists owned values that are not yet in _stmtTemps.
    private void EmitPendingCheck(IEnumerable<string>? extra = null)
    {
        var pending = Call("arc_get_exception", []);
        var has = Compare(LLVMIntPredicate.LLVMIntNE, "ptr", pending, "null");
        string unwindL = L("exc"), continueL = L("cont");
        Branch(has, unwindL, continueL);
        Label(unwindL);
        EmitUnwind(extra);
        Label(continueL);
    }

    // The runtime helper repeats the failed test and raises the exception, so
    // only the failure path calls it and the success path reads no flag.
    private void EmitFailureCheck(string failed, string helper, Argument[] arguments)
    {
        string failL = L("fail"), continueL = L("cont");
        Branch(failed, failL, continueL);
        Label(failL);
        Call(helper, arguments);
        EmitUnwind();
        Label(continueL);
    }

    private void EmitUnwind(IEnumerable<string>? extra = null)
    {
        if (extra != null)
        {
            foreach (var value in extra)
            {
                Call("arc_release", [new("ptr", value)]);
            }
        }

        for (var scope = _pinScopes.Count - 1; scope >= 0; scope--)
        {
            ReleasePins(_pinScopes[scope]);
        }

        for (var i = _stmtTemps.Count - 1; i >= 0; i--)
        {
            Call("arc_release", [new("ptr", _stmtTemps[i])]);
        }

        for (var i = _stmtStructTemps.Count - 1; i >= 0; i--)
        {
            var (type, addr) = _stmtStructTemps[i];
            DropStruct(type, addr);
        }

        Jump(UnwindTarget());
    }

    private bool NeedsNullCheck(BoundExpr receiver) =>
        receiver.Type.IsReferenceType
        && receiver is not (BoundThis or BoundNewObject or BoundNewArray or BoundLiteral { LitKind: LiteralKind.String });

    private void EmitNullCheck(BoundExpr receiver, string value)
    {
        if (!NeedsNullCheck(receiver))
        {
            return;
        }

        EmitNullCheck(value);
    }

    private void EmitNullCheck(string value) =>
        EmitFailureCheck(Compare(LLVMIntPredicate.LLVMIntEQ, "ptr", value, "null"), "arc_null_check", [new("ptr", value)]);

    private List<string> BeginPins()
    {
        var pins = new List<string>();
        _pinScopes.Add(pins);
        return pins;
    }

    private void EndPins(List<string> pins)
    {
        ReleasePins(pins);
        _pinScopes.RemoveAt(_pinScopes.Count - 1);
    }

    private void EmitThrow(BoundThrow s)
    {
        string exception;
        if (s.Value != null)
        {
            var mark = _stmtTemps.Count;
            var smark = _stmtStructTemps.Count;
            exception = EmitR(s.Value);
            ReleaseTemps(mark);
            ReleaseStructTemps(smark);
        }
        else if (_catchSlots.Count > 0)
        {
            // 'throw;' passes on the exception the enclosing catch block holds.
            exception = Load("ptr", _catchSlots[^1]);
            Call("arc_retain", [new("ptr", exception)]);
        }
        else
        {
            exception = "null";
        }

        // arc_throw takes the reference. Throwing null raises NullReferenceException.
        Call("arc_throw", [new("ptr", exception)]);
        Jump(UnwindTarget());
    }

    private void EmitTry(BoundTry t)
    {
        if (t.Finally == null)
        {
            EmitTryCatch(t.Body, t.Catches, t);
        }
        else if (t.Catches.Count == 0)
        {
            EmitProtected(() => EmitStmt(t.Body), () => EmitStmt(t.Finally));
        }
        else
        {
            // try { try { body } catch { ... } } finally { ... }
            EmitProtected(() => EmitTryCatch(t.Body, t.Catches, t), () => EmitStmt(t.Finally));
        }
    }

    // Emits a body whose cleanup has to run however control leaves it: by
    // falling off the end, by a return, or by an exception. The cleanup is
    // emitted once for each of those paths. On the exception path the exception
    // is set aside while the cleanup runs, so that code such as Dispose or a
    // finally block does not see it as its own. If the cleanup throws, that
    // exception replaces the one that was set aside.
    private void EmitProtected(Action emitBody, Action cleanup)
    {
        var region = new Region { Label = L("unwind"), Cleanup = cleanup };
        _regions.Add(region);
        emitBody();
        _regions.Remove(region);

        var endL = L("protected.end");
        if (!_terminated)
        {
            cleanup();
            if (!_terminated)
            {
                Jump(endL);
            }
        }

        if (region.Used)
        {
            Label(region.Label);
            var saved = NewHiddenSlot();
            var pending = Call("arc_get_exception", []);
            Call("arc_set_exception", [new("ptr", "null")]);
            Call("arc_assign_take", [new("ptr", saved), new("ptr", pending)]);
            cleanup();
            var restored = Load("ptr", saved);
            Store("ptr", "null", saved);
            Call("arc_set_exception", [new("ptr", restored)]);
            Jump(UnwindTarget());
        }

        Label(endL);
    }

    private void EmitTryCatch(BoundBlock body, List<BoundCatch> catches, BoundTry? statement = null)
    {
        var region = new Region { Label = L("catch.dispatch"), Try = statement };
        _regions.Add(region);
        EmitStmt(body);
        _regions.Remove(region);

        var endL = L("try.end");
        if (!_terminated)
        {
            Jump(endL);
        }

        if (region.Used || statement?.PreserveCatchLabels == true)
        {
            // The catch clauses are outside the region: an exception thrown in
            // one goes to the enclosing handler.
            Label(region.Label);
            var pending = Call("arc_get_exception", []);
            var caughtAll = false;
            foreach (var clause in catches)
            {
                var bodyL = L("catch.body");
                string? nextL = null;
                if (clause.ExceptionType == null)
                {
                    caughtAll = true;
                    Jump(bodyL);
                }
                else
                {
                    nextL = L("catch.next");
                    var test = Call("arc_is_instance", [new("ptr", pending), new("ptr", $"@{clause.ExceptionType.Name}__ti")]);
                    var matches = Compare(LLVMIntPredicate.LLVMIntNE, "i32", test, "0");
                    Branch(matches, $"{bodyL}", $"{nextL}");
                }

                Label(bodyL);
                EmitCatchBody(clause, endL);
                if (caughtAll)
                {
                    break;
                }

                Label(nextL!);
            }

            if (!caughtAll)
            {
                Jump(UnwindTarget());
            }
        }

        Label(endL);
    }

    // The catch block owns the exception from here on. It holds one reference
    // in a hidden slot, which 'throw;' reads, and a second in the catch
    // variable. Both are released when the block completes normally, and at
    // func.exit if it leaves by a return or another exception.
    private void EmitCatchBody(BoundCatch clause, string endL)
    {
        var held = NewHiddenSlot();
        var exception = Call("arc_get_exception", []);
        Call("arc_set_exception", [new("ptr", "null")]);
        Call("arc_assign_take", [new("ptr", held), new("ptr", exception)]);
        string? variableSlot = null;
        if (clause.Variable != null)
        {
            variableSlot = _localSlot[clause.Variable.Id];
            Call("arc_retain", [new("ptr", exception)]);
            Call("arc_assign_take", [new("ptr", variableSlot), new("ptr", exception)]);
        }

        _catchSlots.Add(held);
        EmitStmt(clause.Body);
        _catchSlots.RemoveAt(_catchSlots.Count - 1);
        if (_terminated)
        {
            return;
        }

        if (variableSlot != null)
        {
            Call("arc_assign_take", [new("ptr", variableSlot), new("ptr", "null")]);
        }

        Call("arc_assign_take", [new("ptr", held), new("ptr", "null")]);
        Jump(endL);
    }

    private void EmitUsing(BoundUsing u)
    {
        // 1. initialise the resource slot; the initializer yields an owned (+1)
        //    value that is transferred into the slot like any local declaration
        if (u.ResourceInit != null)
        {
            var mark = _stmtTemps.Count;
            var smark = _stmtStructTemps.Count;
            var v = EmitR(u.ResourceInit);
            var slot = _localSlot[u.Resource.Id];
            if (u.Resource.Type.IsReferenceType)
            {
                Call("arc_assign_take", [new("ptr", slot), new("ptr", v)]);
            }
            else
            {
                Store(u.Resource.Type.LlvmType, v, slot);
            }

            ReleaseTemps(mark);
            ReleaseStructTemps(smark);
        }

        // 2. body and cleanup. The cleanup runs on the normal path, before a
        //    return, and when an exception leaves the body.
        EmitProtected(() => EmitStmt(u.Body), () => EmitUsingCleanup(u));
    }

    private void EmitUsingCleanup(BoundUsing u)
    {
        var slot = _localSlot[u.Resource.Id];
        if (u.Dispose != null)
        {
            // Dispose is skipped for a null resource, as C# skips Dispose when
            // the resource is null. The receiver is read (+1) for the call and
            // released again as a temporary, so the read is balanced; the
            // slot's own +1 is released below.
            var cur = Load("ptr", slot);
            var notNull = Compare(LLVMIntPredicate.LLVMIntNE, "ptr", cur, "null");
            string callL = L("using.call"), endL = L("using.end");
            Branch(notNull, $"{callL}", $"{endL}");
            Label(callL);
            var mark = _stmtTemps.Count;
            EmitCall(new BoundCall
            {
                Receiver = new BoundLocal { Symbol = u.Resource, Type = u.Resource.Type },
                Method = u.Dispose,
                Arguments = [],
                Type = u.Dispose.ReturnType,
                Virtual = u.DisposeVirtual,
                Interface = u.DisposeInterface,
                Selector = u.DisposeSelector
            });
            ReleaseTemps(mark);
            Jump(endL);
            Label(endL);
        }

        // release the resource and clear the slot, so the func.exit release of
        // this local becomes a no-op on paths that reach here
        var v = Load("ptr", slot);
        Call("arc_release", [new("ptr", v)]);
        Store("ptr", "null", slot);
    }

    private void ReleaseTemps(int mark)
    {
        for (var i = _stmtTemps.Count - 1; i >= mark; i--)
        {
            Call("arc_release", [new("ptr", _stmtTemps[i])]);
        }

        _stmtTemps.RemoveRange(mark, _stmtTemps.Count - mark);
    }

    private void ReleaseStructTemps(int mark)
    {
        for (var i = _stmtStructTemps.Count - 1; i >= mark; i--)
        {
            var (type, addr) = _stmtStructTemps[i];
            DropStruct(type, addr);
        }

        _stmtStructTemps.RemoveRange(mark, _stmtStructTemps.Count - mark);
    }

    private string EmitR(BoundExpr e)
    {
        switch (e)
        {
            case BoundLiteral l: return EmitLiteral(l);
            case BoundTakeLocal taken: return EmitTakeLocal(taken);
            case BoundLocal { Symbol.ManagedOwner: not null } alias:
            {
                var address = AliasAddress(alias);
                return EmitManagedSlotRead(address, alias.Type, Load("ptr", _localSlot[alias.Symbol.ManagedOwner!.Id]));
            }
            case BoundLocal lo:
                // A struct local is its own storage: it evaluates to the
                // address of its blob, never a loaded value.
                if (lo.Type.Kind == TypeKind.Struct)
                {
                    return _localSlot[lo.Symbol.Id];
                }

                var slot = _localSlot[lo.Symbol.Id];
                if (lifetime.IsMove(lo) || lifetime.IsArgumentMove(lo))
                {
                    var moved = Load("ptr", slot);
                    Store("ptr", "null", slot);
                    if (lifetime.IsArgumentMove(lo))
                    {
                        Store("ptr", moved, $"%moved.arg{lo.Symbol.Id}");
                    }

                    return moved;
                }

                return lifetime.IsBorrowed(lo)
                    ? Load("ptr", slot)
                    : EmitLoadSlot(slot, lo.Type);
            case BoundParam p:
                return lifetime.IsBorrowed(p)
                    ? Load("ptr", $"%arg{p.Symbol.Index}")
                    : EmitLoadParam(p);
            case BoundThis:
            {
                if (_curMethod.Owner.Kind == TypeKind.Struct)
                {
                    var ty = _curMethod.Owner.LlvmType;
                    return Load("ptr", "%this.addr");
                }

                Call("arc_retain", [new("ptr", "%this")]);
                return Load("ptr", "%this.addr");
            }
            case BoundFieldAccess fa: return EmitFieldAccess(fa);
            case BoundLength len: return EmitLength(len);
            case BoundStringOp text: return EmitStringOp(text);
            case BoundIntTryParse tryParse: return EmitIntTryParse(tryParse);
            case BoundNativeIoCall ioCall: return EmitNativeIoCall(ioCall);
            case BoundCall c: return EmitCall(c);
            case BoundReflection reflection: return EmitReflection(reflection);
            case BoundArrayExactTypeCheck check:
            {
                var array = EmitR(check.Array);
                TrackReferenceTemp(check.Array, array);
                Call("arc_array_require_exact_type", [new("ptr", array), new("ptr", ArrayElementIdentity(check.ElementType))]);
                EmitPendingCheck();
                return "";
            }
            case BoundNewObject n: return EmitNewObject(n);
            case BoundNewArray a: return EmitNewArray(a);
            case BoundIndex ix: return EmitIndexRead(ix);
            case BoundArraySlice slice: return EmitArraySlice(slice);
            case BoundBinary b: return EmitBinary(b);
            case BoundUnary u: return EmitUnary(u);
            case BoundAssign asn: return EmitAssign(asn);
            case BoundIncrement increment: return EmitIncrement(increment);
            case BoundSequence sequence: return EmitSequence(sequence);
            case BoundOperatorUpdate update: return EmitOperatorUpdate(update);
            case BoundNumericCompound compound: return EmitNumericCompound(compound);
            case BoundStringCompound compound: return EmitStringCompound(compound);
            case BoundDelegateCompound compound: return EmitDelegateCompound(compound);
            case BoundFunctionAddress address:
                return Record(LLVMValueRef.CreateConstPtrToInt(LookupFunction(address.Method.MangledName).Value, Type("i64")));
            case BoundConversion cv: return EmitConversion(cv);
            case BoundIs i: return EmitIs(i);
            case BoundUnbox unbox: return EmitUnbox(unbox);
            case BoundIdentityHash identity: return EmitIdentityHash(identity);
            case BoundPatternTest pattern: return EmitPatternTest(pattern);
            case BoundChoice choice: return EmitChoice(choice);
            case BoundSwitchFailure failure: return EmitSwitchFailure(failure);
            case BoundPatternInput input: return EmitPatternInput(input);
            case BoundPatternBinding binding: return EmitPatternBinding(binding);
            case BoundAs a: return EmitAs(a);
            case BoundSameType same: return EmitSameType(same);
            case BoundDecimalOp decimalOp: return EmitDecimalOp(decimalOp);
            case BoundByRefArg br: return EmitR(br.Lvalue);
            case BoundWeakRefNew wn: return EmitWeakRefNew(wn);
            case BoundWeakRefTryGet wt: return EmitWeakRefTryGet(wt);
            case BoundWeakRefSet ws: return EmitWeakRefSet(ws);
            case BoundConsoleCall cc: return EmitConsole(cc);
            case BoundGcCall gc: return EmitGc(gc);
            default: return "0";
        }
    }

    private string EmitTakeLocal(BoundTakeLocal taken)
    {
        var type = taken.Type;
        var slot = _localSlot[taken.Symbol.Id];
        var value = Load(type.LlvmType, slot);
        if (type.IsReferenceType)
        {
            Store("ptr", "null", slot);
            return value;
        }

        // Transfer ownership of the fields to a statement temporary.
        var temporary = NewStructTemp(type);
        Store(type.LlvmType, "zeroinitializer", slot);
        Store(type.LlvmType, value, temporary);
        return temporary;
    }

    private string EmitLiteral(BoundLiteral l)
    {
        switch (l.LitKind)
        {
            case Syntax.LiteralKind.Int: return l.IntValue.ToString();
            case Syntax.LiteralKind.Char: return l.IntValue.ToString();
            case Syntax.LiteralKind.Long: return l.IntValue.ToString();
            case Syntax.LiteralKind.UInt: return ((uint)l.IntValue).ToString();
            case Syntax.LiteralKind.ULong: return ((ulong)l.IntValue).ToString();
            case Syntax.LiteralKind.Float:
            {
                var d = FormatFloatConstant((double)l.FloatValue);
                return Cast(LLVMOpcode.LLVMFPTrunc, "double", d, "float");
            }
            case Syntax.LiteralKind.Double:
                return FormatFloatConstant(l.FloatValue);
            case Syntax.LiteralKind.Bool: return l.BoolValue ? "1" : "0";
            case Syntax.LiteralKind.Null: return "null";
            case Syntax.LiteralKind.String:
            {
                var len = l.StringValue.Length;
                var g = $"@.str.{_strId++}";
                var data = CreateDataArray(_context.Int16Type, MemoryMarshal.AsBytes(l.StringValue.AsSpan()));
                DefineGlobal(g, data.TypeOf, data, isPrivate: true, isConstant: true);
                return Call("arc_str_literal", [new("ptr", g), new("i64", $"{len}"), new("ptr", AllocationSiteOperand(l.Site))]);
            }
        }

        return "0";
    }

    private string EmitLoadSlot(string slot, TypeSymbol type)
    {
        var v = Load(type.LlvmType, slot);
        if (type.IsReferenceType)
        {
            Call("arc_retain", [new("ptr", v)]);
        }

        return v;
    }

    // A managed address may alias a static or heap slot, even when it has no
    // associated heap owner. Use the synchronised path while workers are active.
    private string EmitManagedSlotRead(string address, TypeSymbol type, string owner = "null")
    {
        if (type.Kind == TypeKind.Struct)
        {
            return address;
        }

        return type.IsReferenceType
            ? Call("arc_load_strong_container", [new("ptr", owner), new("ptr", address)])
            : Load(type.LlvmType, address);
    }

    private string EmitLoadParam(BoundParam p)
    {
        if (p.Type.Kind == TypeKind.Struct)
        {
            // A struct parameter is storage, not a loadable scalar: evaluate
            // it to the address of the value (the caller's storage when it is
            // passed by reference).
            if (!p.ByRef)
            {
                return $"%a{p.Symbol.Index}";
            }

            return Load("ptr", $"%arg{p.Symbol.Index}");
        }

        if (!p.ByRef)
        {
            return EmitLoadSlot($"%arg{p.Symbol.Index}", p.Type);
        }

        var ptr = Load("ptr", $"%arg{p.Symbol.Index}");
        return EmitManagedSlotRead(ptr, p.Type, $"%a{p.Symbol.Index}.owner");
    }

    // Address a ref/out/in slot. When the slot lives inside a heap object, that
    // object is pinned for the rest of the call: stack locals, static fields,
    // and by-ref parameters borrowed from the caller already outlive it.
    private string AliasAddress(BoundLocal alias) =>
        Load("ptr", _localSlot[alias.Symbol.Id]);

    private string EmitManagedAddress(BoundExpr lval, List<string> pins, bool allowCovariant = false)
    {
        switch (lval)
        {
            case BoundCall { Method.ReturnsManagedReference: true } call:
                return EmitCall(call, addressOwners: pins);
            case BoundChoice { IsRef: true } choice:
                return EmitManagedChoice(choice, pins, allowCovariant);
            case BoundLocal { Symbol.ManagedOwner: { } owner } alias:
                PinOwner(pins, Load("ptr", _localSlot[owner.Id]));
                return AliasAddress(alias);
            case BoundLocal lo:
                return _localSlot[lo.Symbol.Id];
            case BoundParam p:
                if (p.ByRef)
                {
                    PinOwner(pins, $"%a{p.Symbol.Index}.owner");
                    return Load("ptr", $"%arg{p.Symbol.Index}");
                }

                return p.Type.Kind == TypeKind.Struct ? $"%a{p.Symbol.Index}" : $"%arg{p.Symbol.Index}";
            case BoundThis th when th.Type.Kind == TypeKind.Struct:
            {
                var ty = th.Type.LlvmType;
                return Load("ptr", "%this.addr");
            }
            case BoundFieldAccess { Field.IsManagedReference: true } field:
            {
                var slot = RefFieldSlot(field);
                var pair = Load("%ManagedRef", slot);
                var address = Extract("%ManagedRef", pair, 0);
                var owner = Extract("%ManagedRef", pair, 1);
                PinOwner(pins, owner);
                EmitNullCheck(address);
                return address;
            }
            case BoundFieldAccess { Field.IsStatic: true } fa:
                return StaticFieldAddress(fa.Field);
            case BoundFieldAccess fa:
            {
                var receiver = fa.Receiver!;
                string basePtr;
                if (receiver.Type.IsReferenceType)
                {
                    basePtr = EmitR(receiver);
                    TrackReferenceTemp(receiver, basePtr);
                    EmitNullCheck(receiver, basePtr);
                    PinOwner(pins, basePtr);
                }
                else if (receiver.Type.Kind == TypeKind.Struct)
                {
                    basePtr = EmitManagedAddress(receiver, pins);
                }
                else
                {
                    basePtr = EmitR(receiver);
                }

                return FieldAddr(basePtr, receiver.Type, fa.Field);
            }
            case BoundIndex ix:
            {
                var arr = EmitR(ix.Receiver);
                TrackReferenceTemp(ix.Receiver, arr);
                PinOwner(pins, arr);
                var idx = EmitArrayIndex(ix.Index);
                var address = ElemAddr(arr, idx, ix.Type, forceBounds: ix.RequiresBoundsCheck);
                if (ix.Type.IsReferenceType && !allowCovariant)
                {
                    Call("arc_array_require_exact_type", [new("ptr", arr), new("ptr", ArrayElementIdentity(ix.Type))]);
                    EmitPendingCheck();
                }

                return address;
            }
        }

        return "null";
    }

    private string EmitManagedChoice(BoundChoice choice, List<string> pins, bool allowCovariant)
    {
        var yes = L("ref.yes");
        var no = L("ref.no");
        var end = L("ref.end");
        var condition = EmitR(choice.Condition);
        Branch(condition, yes, no);

        (string Address, string Owner, string Block) Arm(string label, BoundExpr expression)
        {
            Label(label);
            var mark = _stmtTemps.Count;
            var structMark = _stmtStructTemps.Count;
            var armPins = BeginPins();
            var address = EmitManagedAddress(expression, armPins, allowCovariant);
            var owner = armPins.Count == 0 ? "null" : armPins[0];
            armPins.Clear();
            EndPins(armPins);
            ReleaseTemps(mark);
            ReleaseStructTemps(structMark);
            var block = _block;
            Jump(end);
            return (address, owner, block);
        }

        var whenTrue = Arm(yes, choice.WhenTrue);
        var whenFalse = Arm(no, choice.WhenFalse);
        Label(end);
        var result = Phi("ptr", [(whenTrue.Address, whenTrue.Block), (whenFalse.Address, whenFalse.Block)]);
        pins.Add(Phi("ptr", [(whenTrue.Owner, whenTrue.Block), (whenFalse.Owner, whenFalse.Block)]));
        return result;
    }

    private void PinOwner(List<string> pins, string owner)
    {
        Call("arc_retain", [new("ptr", owner)]);
        pins.Add(owner);
    }

    private void ReleasePins(List<string> pins)
    {
        for (var i = pins.Count - 1; i >= 0; i--)
        {
            Call("arc_release", [new("ptr", pins[i])]);
        }
    }

    private string FieldAddr(string basePtr, TypeSymbol recvType, FieldSymbol f)
    {
        if (recvType.Kind == TypeKind.Struct)
        {
            // Struct storage is an opaque blob of 8-byte slots: address the
            // field by its slot index, then cast to the field's type.
            var sp = Gep(recvType.LlvmType, basePtr, [new("i64", "0"), new("i64", $"{f.ByteOffset / 8}")]);
            return sp;
        }

        var p = Gep("i8", basePtr, [new("i64", $"{f.ByteOffset}")]);
        return p;
    }

    private string RefFieldSlot(BoundFieldAccess field)
    {
        var receiver = field.Receiver!;
        return FieldAddr(EmitR(receiver), receiver.Type, field.Field);
    }

    private string EmitFieldAccess(BoundFieldAccess fa)
    {
        if (fa.Field.IsManagedReference)
        {
            var pins = BeginPins();
            var address = EmitManagedAddress(fa, pins);
            var owner = pins.Count == 0 ? "null" : pins[0];
            _stmtTemps.AddRange(pins);
            pins.Clear();
            EndPins(pins);
            return EmitManagedSlotRead(address, fa.Type, owner);
        }

        // A struct-typed field is addressed, not loaded: its value lives
        // inline in the owner.
        if (fa.Type.Kind == TypeKind.Struct)
        {
            return EmitStructFieldAddress(fa);
        }

        return EmitFieldRead(fa);
    }

    private string EmitStructFieldAddress(BoundFieldAccess fa)
    {
        if (fa.Field.IsStatic)
        {
            return StaticFieldAddress(fa.Field);
        }

        var receiver = fa.Receiver!;
        var recv = EmitR(receiver);
        if (receiver.Type.IsReferenceType)
        {
            _stmtTemps.Add(recv);
            EmitNullCheck(receiver, recv);
        }

        return FieldAddr(recv, receiver.Type, fa.Field);
    }

    private string StaticFieldAddress(FieldSymbol field)
    {
        EmitTypeInitialiserCall(field.Owner);
        return field.MangledStatic;
    }

    private void EmitTypeInitialiserCall(TypeSymbol owner)
    {
        if (owner.StaticFieldInitialiser is { } initialiser && _curMethod != initialiser)
        {
            Call(initialiser.MangledName, []);
            EmitPendingCheck();
        }
    }

    private static string TypeFailureSlot(MethodSymbol initialiser) => $"@{initialiser.MangledName}.failure";

    private void EmitCachedTypeFailure(MethodSymbol initialiser)
    {
        var slot = TypeFailureSlot(initialiser);
        DefineGlobal(slot, Type("ptr"), Value("ptr", "null"), isPrivate: true);
        var cached = Load("ptr", slot);
        var hasFailure = Compare(LLVMIntPredicate.LLVMIntNE, "ptr", cached, "null");
        Branch(hasFailure, "type.failed", "type.check");
        Label("type.failed");
        Call("arc_retain", [new("ptr", cached)]);
        Call("arc_set_exception", [new("ptr", cached)]);
        Jump("func.exit");
        Label("type.check");
    }

    private void EmitTypeFailure(MethodSymbol initialiser)
    {
        var type = _program.Types.Single(candidate => candidate.Name == "System.TypeInitializationException");
        var constructor = type.Methods.Single(candidate => candidate.IsConstructor && candidate.Parameters.Count == 2);
        var cause = Call("arc_get_exception", []);
        Call("arc_set_exception", [new("ptr", "null")]);
        var site = SiteOperand(initialiser.Owner.Name);
        var wrapper = Call("arc_alloc", [new("ptr", $"@{type.Name}__ti"), new("ptr", site)]);
        var length = Encoding.UTF8.GetByteCount(initialiser.Owner.Name);
        var name = Call("arc_str_lit", [new("ptr", site), new("i64", length), new("ptr", site)]);
        Call(constructor.MangledName, [new("ptr", wrapper), new("ptr", name), new("ptr", cause)]);
        Call("arc_release", [new("ptr", name)]);
        Call("arc_release", [new("ptr", cause)]);
        Call("arc_store_strong", [new("ptr", TypeFailureSlot(initialiser)), new("ptr", wrapper)]);
        Call("arc_set_exception", [new("ptr", wrapper)]);
    }

    private string EmitFieldRead(BoundFieldAccess fa)
    {
        if (fa.Field.IsStatic)
        {
            var g = StaticFieldAddress(fa.Field);
            if (fa.Field.IsWeak)
            {
                return Call("arc_load_weak", [new("ptr", g)]);
            }

            if (fa.Field.Type.IsReferenceType)
            {
                return Call("arc_load_strong_static", [new("ptr", g)]);
            }

            return Load(fa.Field.Type.LlvmType, g);
        }

        var receiver = fa.Receiver!;
        var recv = EmitR(receiver);
        TrackReferenceTemp(receiver, recv);
        EmitNullCheck(receiver, recv);

        var addr = FieldAddr(recv, receiver.Type, fa.Field);
        if (fa.Field.IsWeak)
        {
            var pp = addr;
            return Call("arc_load_weak", [new("ptr", pp)]);
        }

        if (fa.Field.Type.IsReferenceType)
        {
            if (receiver.Type.IsReferenceType)
            {
                return Call("arc_load_strong_container", [new("ptr", recv), new("ptr", addr)]);
            }

            var val = Load(fa.Field.Type.LlvmType, addr);
            Call("arc_retain", [new("ptr", val)]);
            return val;
        }

        return Load(fa.Field.Type.LlvmType, addr);
    }

    private string EmitLength(BoundLength len)
    {
        var recv = EmitR(len.Receiver);
        TrackReferenceTemp(len.Receiver, recv);
        EmitNullCheck(len.Receiver, recv);
        return Cast(LLVMOpcode.LLVMTrunc, "i64", LoadLength(recv), "i32");
    }

    // Arrays and strings both keep their length at offset 24. The caller has
    // already proved that the reference is not null.
    private string LoadLength(string reference) =>
        Load("i64", Gep("i8", reference, [new("i64", "24")]));

    private string EmitStringOp(BoundStringOp text)
    {
        if (text.Op == StringOp.ToString && text.Receiver is { Type.Kind: not TypeKind.String } primitive)
        {
            return EmitStringOperand(primitive);
        }

        if (text.Op == StringOp.Align)
        {
            var value = EmitStringOperand(text.Receiver!);
            _stmtTemps.Add(value);
            var width = EmitR(text.Arguments[0]);
            return Call("arc_str_align", [new("ptr", value), new("i32", $"{width}")]);
        }

        if (text.Op == StringOp.Format)
        {
            var (value, kind) = EmitFormatValue(text.Receiver!);
            var pattern = EmitR(text.Arguments[0]);
            TrackReferenceTemp(text.Arguments[0], pattern);
            var result = Call("arc_str_format_value", [new("i64", value), new("i32", kind), new("ptr", pattern)]);
            EmitPendingCheck();
            return result;
        }

        if (text.Op == StringOp.CompositeFormat)
        {
            return EmitCompositeFormat(text.Arguments);
        }

        string? receiver = null;
        if (text.Receiver is { } instance)
        {
            receiver = EmitR(instance);
            TrackReferenceTemp(instance, receiver);
        }

        var arguments = new string[text.Arguments.Count];
        for (var i = 0; i < text.Arguments.Count; i++)
        {
            var argument = text.Arguments[i];
            var ordinal = i;
            if (argument is BoundNamedArgument named)
            {
                ordinal = named.Ordinal;
                argument = named.Value;
            }

            var value = EmitR(argument);
            TrackReferenceTemp(argument, value);
            arguments[ordinal] = value;
        }

        if (text.Receiver is { } checkedReceiver && receiver != null)
        {
            EmitNullCheck(checkedReceiver, receiver);
        }

        switch (text.Op)
        {
            case StringOp.ToString:
                Call("arc_retain", [new("ptr", receiver!)]);
                return receiver!;
            case StringOp.Index:
            {
                var unit = Call("arc_str_index", [new("ptr", receiver!), new("i32", arguments[0])]);
                EmitPendingCheck();
                return unit;
            }
            case StringOp.Equals:
            {
                var left = receiver ?? arguments[0];
                var right = arguments[^1];
                var equal = Call("arc_str_equal", [new("ptr", left), new("ptr", right)]);
                return Compare(LLVMIntPredicate.LLVMIntNE, "i32", equal, "0");
            }
            case StringOp.CheckedLength:
                return Call("arc_str_check_length", [new("i64", arguments[0])]);
            case StringOp.CopyToChars:
                Call("arc_str_copy_to_chars", [new("ptr", arguments[0]), new("ptr", arguments[1]), new("i32", arguments[2])]);
                EmitPendingCheck();
                return "0";
            case StringOp.FromChars:
            {
                var result = Call("arc_str_from_chars", [new("ptr", arguments[0]), new("i32", arguments[1])]);
                EmitPendingCheck();
                return result;
            }
            case StringOp.Hash:
                return Call("arc_str_hash", [new("ptr", arguments[0])]);
            case StringOp.Compare:
                return Call("arc_str_compare", [new("ptr", arguments[0]), new("ptr", arguments[1])]);
            case StringOp.Substring:
            {
                var count = arguments.Length == 2 ? arguments[1] : "0";
                var hasCount = arguments.Length == 2 ? 1 : 0;
                var slice = Call("arc_str_substring", [new("ptr", receiver!), new("i32", arguments[0]), new("i32", $"{count}"), new("i32", hasCount)]);
                EmitPendingCheck();
                return slice;
            }
            case StringOp.IsNullOrEmpty:
            {
                var length = Call("arc_str_length", [new("ptr", arguments[0])]);
                return Compare(LLVMIntPredicate.LLVMIntEQ, "i64", length, "0");
            }
            case StringOp.Trim:
                return Call("arc_str_trim", [new("ptr", receiver!)]);
            case StringOp.NewLine:
                return Call("arc_str_newline", []);
            case StringOp.ReadLine:
                return Call("arc_console_read_line", []);
            case StringOp.GetEnvironmentVariable:
            {
                var value = Call("arc_get_environment_variable", [new("ptr", arguments[0])]);
                EmitPendingCheck();
                return value;
            }
            case StringOp.Replace:
            {
                var replaced = Call("arc_str_replace", [new("ptr", receiver!), new("ptr", arguments[0]), new("ptr", arguments[1])]);
                EmitPendingCheck();
                return replaced;
            }
            case StringOp.ReplaceChar:
                return Call("arc_str_replace_char", [new("ptr", receiver!), new("i32", arguments[0]), new("i32", arguments[1])]);
            case StringOp.Concat:
            {
                var result = arguments[0];
                for (var i = 1; i < arguments.Length; i++)
                {
                    result = Call("arc_str_concat", [new("ptr", result), new("ptr", arguments[i])]);
                    if (i < arguments.Length - 1)
                    {
                        _stmtTemps.Add(result);
                    }
                }

                return result;
            }
            case StringOp.IsNullOrWhiteSpace:
            {
                var blank = Call("arc_str_is_blank", [new("ptr", arguments[0])]);
                return Compare(LLVMIntPredicate.LLVMIntNE, "i32", blank, "0");
            }
            case StringOp.IndexOfChar:
            case StringOp.ContainsChar:
            {
                var index = Call("arc_str_find_char", [new("ptr", receiver!), new("i32", arguments[0])]);
                return text.Op == StringOp.IndexOfChar ? index : Compare(LLVMIntPredicate.LLVMIntSGE, "i32", index, "0");
            }
            case StringOp.Contains:
            case StringOp.IndexOf:
            case StringOp.StartsWith:
            case StringOp.EndsWith:
            {
                var mode = text.Op == StringOp.StartsWith ? 1 : text.Op == StringOp.EndsWith ? 2 : 0;
                var index = Call("arc_str_find", [new("ptr", receiver!), new("ptr", arguments[0]), new("i32", mode)]);
                EmitPendingCheck();
                return text.Op == StringOp.IndexOf ? index : Compare(LLVMIntPredicate.LLVMIntSGE, "i32", index, "0");
            }
            case StringOp.CompareComparison:
            {
                var cmp = Call("arc_str_compare_ex", [new("ptr", arguments[0]), new("ptr", arguments[1]), new("i32", arguments[2])]);
                EmitPendingCheck();
                return cmp;
            }
            case StringOp.EqualsComparison:
            {
                var left = receiver ?? arguments[0];
                var right = receiver != null ? arguments[0] : arguments[1];
                var comp = receiver != null ? arguments[1] : arguments[2];
                var cmp = Call("arc_str_compare_ex", [new("ptr", left), new("ptr", right), new("i32", comp)]);
                EmitPendingCheck();
                return Compare(LLVMIntPredicate.LLVMIntEQ, "i32", cmp, "0");
            }
            case StringOp.ContainsComparison:
            case StringOp.IndexOfComparison:
            case StringOp.StartsWithComparison:
            case StringOp.EndsWithComparison:
            {
                var mode = text.Op == StringOp.StartsWithComparison ? 1 : text.Op == StringOp.EndsWithComparison ? 2 : 0;
                var hasStart = text.Op == StringOp.IndexOfComparison && arguments.Length == 3;
                var start = hasStart ? arguments[1] : "0";
                var comp = hasStart ? arguments[2] : arguments[1];
                var index = Call("arc_str_find_ex", [new("ptr", receiver!), new("ptr", arguments[0]), new("i32", start), new("i32", mode), new("i32", comp)]);
                EmitPendingCheck();
                return text.Op == StringOp.IndexOfComparison ? index : Compare(LLVMIntPredicate.LLVMIntSGE, "i32", index, "0");
            }
            default:
                throw new InvalidOperationException($"Unknown string operation {text.Op}");
        }
    }

    private string EmitIntTryParse(BoundIntTryParse tryParse)
    {
        var input = EmitR(tryParse.Input);
        _stmtTemps.Add(input);

        var slot = EntryAlloca("i64");
        var isSigned = tryParse.ValueType.IsUnsignedInteger ? "0" : "1";
        var width = int.Parse(tryParse.ValueType.LlvmType.AsSpan(1), System.Globalization.CultureInfo.InvariantCulture);
        var ok = Call("arc_int_try_parse", [new("ptr", input), new("i32", isSigned), new("i32", width.ToString()), new("ptr", slot)]);
        var parsed64 = Load("i64", slot);
        var finalVal = width == 64 ? parsed64 : Cast(LLVMOpcode.LLVMTrunc, "i64", parsed64, tryParse.ValueType.LlvmType);
        var pins = BeginPins();
        var targetAddr = EmitManagedAddress(tryParse.Target, pins);
        Store(tryParse.ValueType.LlvmType, finalVal, targetAddr);
        EndPins(pins);
        return Compare(LLVMIntPredicate.LLVMIntNE, "i32", ok, "0");
    }

    private string EmitNativeIoCall(BoundNativeIoCall ioCall)
    {
        if (ioCall.Name.StartsWith("Math_", StringComparison.Ordinal))
        {
            return EmitNativeMathCall(ioCall);
        }

        if (ioCall.Name.StartsWith("Interlocked_", StringComparison.Ordinal)
            || ioCall.Name.StartsWith("Volatile_", StringComparison.Ordinal))
        {
            var pins = BeginPins();
            var locAddr = EmitManagedAddress(ioCall.Arguments[0], pins);
            string res = ioCall.Name switch
            {
                "Interlocked_Add_I32" => Call("arc_atomic_add_i32", [new("ptr", locAddr), new("i32", EmitR(ioCall.Arguments[1]))]),
                "Interlocked_Exchange_I32" => Call("arc_atomic_xchg_i32", [new("ptr", locAddr), new("i32", EmitR(ioCall.Arguments[1]))]),
                "Interlocked_CompareExchange_I32" => Call("arc_atomic_cas_i32", [new("ptr", locAddr), new("i32", EmitR(ioCall.Arguments[1])), new("i32", EmitR(ioCall.Arguments[2]))]),
                "Interlocked_Add_I64" => Call("arc_atomic_add_i64", [new("ptr", locAddr), new("i64", EmitR(ioCall.Arguments[1]))]),
                "Interlocked_Read_I64" => Call("arc_atomic_load_i64", [new("ptr", locAddr)]),
                "Interlocked_Exchange_I64" => Call("arc_atomic_xchg_i64", [new("ptr", locAddr), new("i64", EmitR(ioCall.Arguments[1]))]),
                "Interlocked_CompareExchange_I64" => Call("arc_atomic_cas_i64", [new("ptr", locAddr), new("i64", EmitR(ioCall.Arguments[1])), new("i64", EmitR(ioCall.Arguments[2]))]),
                "Volatile_Read_I32" => Call("arc_atomic_load_i32", [new("ptr", locAddr)]),
                "Volatile_Read_I64" => Call("arc_atomic_load_i64", [new("ptr", locAddr)]),
                "Volatile_Write_I32" => EmitVoidNativeCall("arc_atomic_store_i32", [new("ptr", locAddr), new("i32", EmitR(ioCall.Arguments[1]))]),
                "Volatile_Write_I64" => EmitVoidNativeCall("arc_atomic_store_i64", [new("ptr", locAddr), new("i64", EmitR(ioCall.Arguments[1]))]),
                "Volatile_Read_Ptr" => Call("arc_atomic_load_ptr", [new("ptr", locAddr)]),
                "Volatile_Write_Ptr" => EmitVoidNativeCall("arc_atomic_store_ptr", [new("ptr", locAddr), new("ptr", EmitR(ioCall.Arguments[1]))]),
                _ => throw new InvalidOperationException($"Unknown Interlocked call {ioCall.Name}")
            };
            EndPins(pins);
            return res;
        }

        var args = new string[ioCall.Arguments.Count];
        for (var i = 0; i < ioCall.Arguments.Count; i++)
        {
            args[i] = EmitR(ioCall.Arguments[i]);
            if (ioCall.Arguments[i].Type.IsReferenceType)
            {
                _stmtTemps.Add(args[i]);
            }
        }

        return ioCall.Name switch
        {
            "Submit" => Call("arc_io_submit", [new("i64", args[0]), new("ptr", args[1]), new("i32", args[2]), new("i32", args[3]), new("i32", args[4])]),
            "Cancel" => EmitVoidNativeCall("arc_io_cancel", [new("i64", args[0])]),
            "Status" => Call("arc_io_status", [new("i64", args[0])]),
            "Finish" => Call("arc_io_finish", [new("i64", args[0]), new("ptr", args[1]), new("i32", args[2])]),
            "Stop" => EmitVoidNativeCall("arc_io_stop", []),
            "LastError" => Call("arc_io_last_error", []),
            "PathSeparator" => Call("arc_io_path_sep", []),
            "Open" => Call("arc_io_open", [new("ptr", args[0]), new("i32", args[1]), new("i32", args[2])]),
            "Close" => Call("arc_io_close", [new("i64", args[0])]),
            "Read" => Call("arc_io_read", [new("i64", args[0]), new("ptr", args[1]), new("i32", args[2]), new("i32", args[3])]),
            "Write" => Call("arc_io_write", [new("i64", args[0]), new("ptr", args[1]), new("i32", args[2]), new("i32", args[3])]),
            "Seek" => Call("arc_io_seek", [new("i64", args[0]), new("i64", args[1]), new("i32", args[2])]),
            "Length" => Call("arc_io_length", [new("i64", args[0])]),
            "FileExists" => Call("arc_io_file_exists", [new("ptr", args[0])]),
            "DirectoryExists" => Call("arc_io_dir_exists", [new("ptr", args[0])]),
            "CreateDirectory" => Call("arc_io_dir_create", [new("ptr", args[0])]),
            "DeleteFile" => Call("arc_io_file_delete", [new("ptr", args[0])]),
            "DeleteDirectory" => Call("arc_io_dir_delete", [new("ptr", args[0])]),
            "ListDirectory" => Call("arc_io_dir_list", [new("ptr", args[0]), new("i32", args[1]), new("ptr", ArrayElementIdentity(ioCall.Type.ElementType!))]),
            "SetLength" => Call("arc_io_set_length", [new("i64", args[0]), new("i64", args[1])]),
            "SameFile" => Call("arc_io_same_file", [new("i64", args[0]), new("i64", args[1])]),
            "MoveFile" => Call("arc_io_file_move", [new("ptr", args[0]), new("ptr", args[1]), new("i32", ZeroExtendBool(args[2]))]),
            "MoveDirectory" => Call("arc_io_dir_move", [new("ptr", args[0]), new("ptr", args[1])]),
            "GetCurrentDirectory" => Call("arc_io_cwd_get", []),
            "SetCurrentDirectory" => Call("arc_io_cwd_set", [new("ptr", args[0])]),
            "GetTempPath" => Call("arc_io_temp_path", []),
            "Net_Startup" => Call("arc_net_startup", []),
            "Net_LastError" => Call("arc_net_last_error", []),
            "Net_Resolve" => Call("arc_net_resolve", [new("ptr", args[0])]),
            "Net_Socket" => Call("arc_net_socket", [new("i32", args[0]), new("i32", args[1]), new("i32", args[2])]),
            "Net_Close" => Call("arc_net_close", [new("i64", args[0])]),
            "Net_Bind" => Call("arc_net_bind", [new("i64", args[0]), new("i32", args[1]), new("ptr", args[2]), new("i32", args[3]), new("i32", args[4])]),
            "Net_Listen" => Call("arc_net_listen", [new("i64", args[0]), new("i32", args[1])]),
            "Net_Shutdown" => Call("arc_net_shutdown", [new("i64", args[0]), new("i32", args[1])]),
            "Net_Connect" => Call("arc_net_connect", [new("i64", args[0]), new("i32", args[1]), new("ptr", args[2]), new("i32", args[3]), new("i32", args[4])]),
            "Net_Accept" => Call("arc_net_accept", [new("i64", args[0])]),
            "Net_Send" => Call("arc_net_send", [new("i64", args[0]), new("ptr", args[1]), new("i32", args[2]), new("i32", args[3])]),
            "Net_Receive" => Call("arc_net_recv", [new("i64", args[0]), new("ptr", args[1]), new("i32", args[2]), new("i32", args[3])]),
            "Net_SendTo" => Call("arc_net_sendto", [new("i64", args[0]), new("ptr", args[1]), new("i32", args[2]), new("i32", args[3]), new("i32", args[4]), new("ptr", args[5]), new("i32", args[6]), new("i32", args[7])]),
            "Net_ReceiveFrom" => Call("arc_net_recvfrom", [new("i64", args[0]), new("ptr", args[1]), new("i32", args[2]), new("i32", args[3])]),
            "Net_GetSockName" => Call("arc_net_getsockname", [new("i64", args[0])]),
            "Net_GetPeerName" => Call("arc_net_getpeername", [new("i64", args[0])]),
            "Net_LastFamily" => Call("arc_net_last_family", []),
            "Net_LastPort" => Call("arc_net_last_port", []),
            "Net_LastScope" => Call("arc_net_last_scope", []),
            "Net_LastAddress" => EmitVoidNativeCall("arc_net_last_address", [new("ptr", args[0])]),
            "Net_Submit" => Call("arc_net_submit", [new("i64", args[0]), new("i32", args[1]), new("ptr", args[2]), new("i32", args[3]), new("i32", args[4]), new("i32", args[5]), new("ptr", args[6]), new("i32", args[7]), new("i32", args[8])]),
            "Net_SubmitDns" => Call("arc_net_submit", [new("i64", "0"), new("i32", "6"), new("ptr", args[0]), new("i32", "0"), new("i32", "0"), new("i32", "0"), new("ptr", "null"), new("i32", "0"), new("i32", "0")]),
            "Net_Cancel" => EmitVoidNativeCall("arc_net_cancel", [new("i64", args[0])]),
            "Net_Status" => Call("arc_net_status", [new("i64", args[0])]),
            "Net_Finish" => Call("arc_net_finish", [new("i64", args[0]), new("ptr", args[1]), new("i32", args[2])]),
            "Net_FinishText" => Call("arc_net_finish_text", [new("i64", args[0])]),
            "Net_FinishHandle" => Call("arc_net_finish_handle", [new("i64", args[0])]),
            "Net_Stop" => EmitVoidNativeCall("arc_net_stop", []),
            "Net_TlsCreate" => Call("arc_tls_create", [new("i64", args[0]), new("ptr", args[1])]),
            "Net_TlsDestroy" => EmitVoidNativeCall("arc_tls_destroy", [new("i64", args[0])]),
            "Time_StopwatchTimestamp" => Call("arc_time_stopwatch_timestamp", []),
            "Time_StopwatchFrequency" => Call("arc_time_stopwatch_frequency", []),
            "Time_UtcNowTicks" => Call("arc_time_utc_now_ticks", []),
            "Parallel_Publish" => EmitVoidNativeCall("arc_publish", [new("ptr", args[0])]),
            "Parallel_PublishAllRoots" => EmitVoidNativeCall("arc_publish_all_roots", []),
            "Parallel_IsShared" => Call("arc_is_shared", [new("ptr", args[0])]),
            "Parallel_SharedRetainCount" => Call("arc_shared_retain_count", []),
            "Parallel_SharedReleaseCount" => Call("arc_shared_release_count", []),
            "Parallel_EnqueueWork" => EmitVoidNativeCall("arc_worker_enqueue", [new("ptr", args[0])]),
            "Parallel_PendingWorkCount" => Call("arc_worker_pending_count", []),
            "Parallel_Lock" => EmitVoidNativeCall("arc_sched_lock", []),
            "Parallel_Unlock" => EmitVoidNativeCall("arc_sched_unlock", []),
            "Parallel_Wait" => EmitVoidNativeCall("arc_sched_wait", []),
            "Parallel_NowMilliseconds" => Call("arc_sched_now_ms", []),
            "Parallel_WaitMilliseconds" => EmitVoidNativeCall("arc_sched_wait_ms", [new("i64", args[0])]),
            "Parallel_NotifyAll" => EmitVoidNativeCall("arc_sched_notify_all", []),
            "Parallel_CurrentThreadId" => Call("arc_current_thread_id", []),
            "Parallel_CurrentThreadIdI32" => Call("arc_current_thread_id_i32", []),
            "Monitor_Enter" => EmitVoidNativeCall("arc_monitor_enter", [new("ptr", args[0])]),
            "Monitor_TryEnter" => Call("arc_monitor_try_enter", [new("ptr", args[0]), new("i32", args[1])]),
            "Monitor_Exit" => Call("arc_monitor_exit", [new("ptr", args[0])]),
            "Monitor_Wait" => Call("arc_monitor_wait", [new("ptr", args[0])]),
            "Monitor_WaitMilliseconds" => Call("arc_monitor_wait_ms", [new("ptr", args[0]), new("i32", args[1])]),
            "Monitor_Pulse" => Call("arc_monitor_pulse", [new("ptr", args[0])]),
            _ => throw new InvalidOperationException($"Unknown NativeIO call {ioCall.Name}")
        };
    }

    private string EmitNativeMathCall(BoundNativeIoCall ioCall)
    {
        string Arg(int index) => EmitR(ioCall.Arguments[index] is BoundByRefArg byRef ? byRef.Lvalue : ioCall.Arguments[index]);

        string OutAddress(int index)
        {
            var pins = BeginPins();
            var target = ioCall.Arguments[index] is BoundByRefArg byRef ? byRef.Lvalue : ioCall.Arguments[index];
            var address = EmitManagedAddress(target, pins);
            EndPins(pins);
            return address;
        }

        string ParseStatus(string runtime, int signed, int bits, string llvmType)
        {
            var input = EmitR(ioCall.Arguments[0]);
            _stmtTemps.Add(input);
            var slot = EntryAlloca("i64");
            var status = Call("arc_int_parse_status", [new("ptr", input), new("i32", signed.ToString()), new("i32", bits.ToString()), new("ptr", slot)]);
            var parsed = Load("i64", slot);
            var value = bits == 64 ? parsed : Cast(LLVMOpcode.LLVMTrunc, "i64", parsed, llvmType);
            Store(llvmType, value, OutAddress(1));
            return status;
        }

        switch (ioCall.Name)
        {
            case "Math_Unary":
                return Call("arc_math_unary", [new("i32", Arg(0)), new("double", Arg(1))]);
            case "Math_Binary":
                return Call("arc_math_binary", [new("i32", Arg(0)), new("double", Arg(1)), new("double", Arg(2))]);
            case "Math_Round":
                return Call("arc_math_round", [new("double", Arg(0)), new("i32", Arg(1)), new("i32", Arg(2))]);
            case "Math_Entropy64":
                return Call("arc_os_entropy64", []);
            case "Math_Int32Status":
                return ParseStatus("arc_int_parse_status", 1, 32, "i32");
            case "Math_Int64Status":
                return ParseStatus("arc_int_parse_status", 1, 64, "i64");
            case "Math_UInt32Status":
                return ParseStatus("arc_int_parse_status", 0, 32, "i32");
            case "Math_UInt64Status":
                return ParseStatus("arc_int_parse_status", 0, 64, "i64");
            case "Math_Int16Status":
                return ParseStatus("arc_int_parse_status", 1, 16, "i16");
            case "Math_UInt16Status":
                return ParseStatus("arc_int_parse_status", 0, 16, "i16");
            case "Math_ByteStatus":
                return ParseStatus("arc_int_parse_status", 0, 8, "i8");
            case "Math_SByteStatus":
                return ParseStatus("arc_int_parse_status", 1, 8, "i8");
            case "Math_Boolean":
            {
                var input = EmitR(ioCall.Arguments[0]);
                _stmtTemps.Add(input);
                var slot = EntryAlloca("i32");
                var ok = Call("arc_bool_try_parse", [new("ptr", input), new("ptr", slot)]);
                var value = Compare(LLVMIntPredicate.LLVMIntNE, "i32", Load("i32", slot), "0");
                Store("i1", value, OutAddress(1));
                return Compare(LLVMIntPredicate.LLVMIntNE, "i32", ok, "0");
            }
            case "Math_Single":
            {
                var input = EmitR(ioCall.Arguments[0]);
                _stmtTemps.Add(input);
                var slot = EntryAlloca("float");
                var ok = Call("arc_float_try_parse", [new("ptr", input), new("ptr", slot)]);
                Store("float", Load("float", slot), OutAddress(1));
                return Compare(LLVMIntPredicate.LLVMIntNE, "i32", ok, "0");
            }
            case "Math_Double":
            {
                var input = EmitR(ioCall.Arguments[0]);
                _stmtTemps.Add(input);
                var slot = EntryAlloca("double");
                var ok = Call("arc_double_try_parse", [new("ptr", input), new("ptr", slot)]);
                Store("double", Load("double", slot), OutAddress(1));
                return Compare(LLVMIntPredicate.LLVMIntNE, "i32", ok, "0");
            }
            case "Math_DecimalStatus":
            {
                var input = EmitR(ioCall.Arguments[0]);
                _stmtTemps.Add(input);
                return Call("arc_dec_parse_status", [new("ptr", input), new("ptr", OutAddress(1))]);
            }
            case "Math_DecimalRound0":
            case "Math_DecimalRound1":
            case "Math_DecimalRoundMode":
            case "Math_DecimalRound":
            {
                var value = EmitR(ioCall.Arguments[0]);
                var digits = ioCall.Name is "Math_DecimalRound1" or "Math_DecimalRound" ? Arg(1) : "0";
                var mode = ioCall.Name == "Math_DecimalRound" ? Arg(2)
                    : ioCall.Name == "Math_DecimalRoundMode" ? Arg(1) : "0";
                var temp = NewStructTemp(ioCall.Type);
                Call("arc_dec_round", [new("ptr", value), new("i32", digits), new("i32", mode), new("ptr", temp)]);
                EmitPendingCheck();
                return temp;
            }
            case "Math_DecimalTruncate":
            case "Math_DecimalFloor":
            case "Math_DecimalCeiling":
            {
                var value = EmitR(ioCall.Arguments[0]);
                var temp = NewStructTemp(ioCall.Type);
                var runtime = ioCall.Name == "Math_DecimalTruncate" ? "arc_dec_truncate"
                    : ioCall.Name == "Math_DecimalFloor" ? "arc_dec_floor" : "arc_dec_ceiling";
                Call(runtime, [new("ptr", value), new("ptr", temp)]);
                EmitPendingCheck();
                return temp;
            }
            default:
                throw new InvalidOperationException($"Unknown NativeMath call {ioCall.Name}");
        }
    }

    private string EmitVoidNativeCall(string name, Argument[] args)
    {
        Call(name, args);
        return "0";
    }

    private (string Value, int Kind) EmitFormatValue(BoundExpr operand)
    {
        if (operand.Type.IsReferenceType || operand.Type.LlvmType == "i8*" || operand.Type.Name is "char" or "bool")
        {
            var text = EmitStringOperand(operand);
            _stmtTemps.Add(text);
            return (Cast(LLVMOpcode.LLVMPtrToInt, "ptr", text, "i64"), 0);
        }

        var value = EmitR(operand);
        var type = operand.Type.LlvmType;
        if (type is "float" or "double")
        {
            var single = type == "float";
            var real = single ? Cast(LLVMOpcode.LLVMFPExt, "float", value, "double") : value;
            return (Cast(LLVMOpcode.LLVMBitCast, "double", real, "i64"), single ? 1 : 2);
        }

        var unsigned = operand.Type.IsUnsignedInteger;
        var width = int.Parse(type.AsSpan(1), System.Globalization.CultureInfo.InvariantCulture);
        var integer = width == 64 ? value : Cast(unsigned ? LLVMOpcode.LLVMZExt : LLVMOpcode.LLVMSExt, type, value, "i64");
        return (integer, unsigned ? width : -width);
    }

    private string EmitCompositeFormat(List<BoundExpr> arguments)
    {
        var count = arguments.Count - 1;
        var slots = T();
        Name(slots, EntryAlloca("i64", $"{2 * count}"));
        var pattern = "null";
        foreach (var argument in arguments.Cast<BoundNamedArgument>())
        {
            if (argument.Ordinal == 0)
            {
                pattern = EmitR(argument.Value);
                TrackReferenceTemp(argument.Value, pattern);
                continue;
            }

            var (value, kind) = EmitFormatValue(argument.Value);
            var index = 2 * (argument.Ordinal - 1);
            var payload = Gep("i64", slots, [new("i64", index)]);
            var tag = Gep("i64", slots, [new("i64", $"{index + 1}")]);
            Store("i64", value, payload);
            Store("i64", kind.ToString(System.Globalization.CultureInfo.InvariantCulture), tag);
        }

        var result = Call("arc_str_composite", [new("ptr", pattern), new("ptr", slots), new("i64", $"{count}")]);
        EmitPendingCheck();
        return result;
    }

    private string EmitCall(BoundCall c, List<string>? addressOwners = null)
    {
        // Pins keep the heap object behind an interior reference alive until
        // this call returns. The callee can drop every named reference to that
        // object; the pin is a retain it cannot see, released only afterwards.
        var pins = BeginPins();
        string? recv = null;
        if (c.Receiver != null)
        {
            if (c.Receiver.Type.Kind == TypeKind.Struct)
            {
                recv = EmitStructReceiver(c.Receiver, pins);
            }
            else
            {
                recv = EmitR(c.Receiver);
                TrackReferenceTemp(c.Receiver, recv);
            }
        }

        var (argVals, lastValue, copies) = EmitArguments(c.Arguments, c.Method.Parameters, pins, c.ReturnsAssignedValue);
        if (c.Receiver != null && recv != null)
        {
            // A call on null fails after the arguments have been evaluated.
            EmitNullCheck(c.Receiver, recv);
        }

        var m = c.Method;
        var ret = ReturnAbiType(m);
        var isVoid = ret == "void";
        string? structResult = null;
        if (m.ReturnType.Kind == TypeKind.Struct && !m.ReturnsManagedReference)
        {
            structResult = NewStructTemp(m.ReturnType);
            argVals = [..argVals, new("ptr", structResult)];
        }

        string result;

        if (c.ThroughDelegate || c.Virtual || c.Interface)
        {
            string fn;
            var receiverArgument = recv;
            if (c.ThroughDelegate)
            {
                // The node's target is the first argument of its function. The
                // node keeps both alive for the whole call, so neither is retained.
                var delegateType = c.Receiver!.Type;
                var targetSlot = FieldAddr(recv!, delegateType, delegateType.DelegateTarget!);
                receiverArgument = Load("ptr", targetSlot);
                var functionSlot = FieldAddr(recv!, delegateType, delegateType.DelegateFunction!);
                var function = Load("i64", functionSlot);
                fn = Cast(LLVMOpcode.LLVMIntToPtr, "i64", function, "ptr");
            }
            else
            {
                var tip = Gep("i8", recv!, [new("i64", "16")]);
                var tipp = tip;
                var ti = Load("ptr", tipp);
                var tableField = c.Interface ? 5 : 3;
                var slot = c.Interface ? c.Selector : m.VtableSlot;
                var tabp = Gep("%TypeInfo", ti, [new("i32", "0"), new("i32", $"{tableField}")]);
                var tab = Load("ptr", tabp);
                var fpp = Gep("ptr", tab, [new("i64", slot)]);
                var fp = Load("ptr", fpp);
                fn = fp;
            }

            Argument[] callArgs = [new("ptr", receiverArgument!), ..argVals];
            if (isVoid)
            {
                IndirectCall("void", fn, callArgs);
                result = "";
            }
            else
            {
                result = IndirectCall(ret, fn, callArgs);
            }
        }
        else
        {
            var parts = new List<Argument>();
            if (!m.IsStatic)
            {
                parts.Add(new("ptr", recv!));
            }

            parts.AddRange(argVals);
            var args = parts.ToArray();
            if (isVoid)
            {
                Call(m.MangledName, args);
                result = "";
            }
            else
            {
                result = Call(m.MangledName, args);
            }
        }

        EmitPendingCheck();
        ReleaseArgumentCopies(copies);
        EndPins(pins);
        if (c.ReturnsAssignedValue)
        {
            if (c.Type.IsReferenceType)
            {
                Call("arc_retain", [new("ptr", lastValue)]);
            }

            return lastValue;
        }

        if (m.ReturnsManagedReference)
        {
            var rawAddress = Extract("%ManagedRef", result, 0);
            var owner = Extract("%ManagedRef", result, 1);
            var address = rawAddress;
            if (addressOwners != null)
            {
                addressOwners.Add(owner);
                return address;
            }

            _stmtTemps.Add(owner);
            return EmitManagedSlotRead(address, m.ReturnType, owner);
        }

        return structResult ?? result;
    }

    private (Argument[] Values, string LastValue, List<(TypeSymbol Type, string Addr)> Copies)
        EmitArguments(List<BoundExpr> args, List<ParamSymbol> parameters, List<string> pins, bool returnsAssignedValue = false)
    {
        var lastValue = "";
        var copies = new List<(TypeSymbol Type, string Addr)>();
        var argVals = new Argument[args.Count][];
        for (var i = 0; i < args.Count; i++)
        {
            var a = args[i];
            var ordinal = i;
            if (a is BoundNamedArgument named)
            {
                ordinal = named.Ordinal;
                a = named.Value;
            }

            var p = ordinal < parameters.Count ? parameters[ordinal] : null;
            if (p != null && p.RefKind != RefKind.None && a is BoundByRefArg bra)
            {
                var pinMark = pins.Count;
                var addr = bra.Kind == RefKind.In ? EmitInAddress(bra.Lvalue, pins) : EmitManagedAddress(bra.Lvalue, pins);
                var owner = pins.Count == pinMark ? "null" : pins[^1];
                argVals[ordinal] = [new("ptr", addr), new("ptr", owner)];
            }
            else if (p?.Type.Kind == TypeKind.Struct)
            {
                var source = EmitR(a);
                var copy = NewStructTemp(p.Type);
                CopyStruct(p.Type, copy, source);
                copies.Add((p.Type, copy));
                argVals[ordinal] = [new("ptr", copy)];
                if (returnsAssignedValue && ordinal == args.Count - 1)
                {
                    lastValue = NewStructTemp(p.Type);
                    CopyStruct(p.Type, lastValue, copy);
                }
            }
            else
            {
                var v = EmitR(a);
                TrackReferenceTemp(a, v);

                argVals[ordinal] = [new(a.Type.LlvmType, v)];
                if (ordinal == args.Count - 1)
                {
                    lastValue = v;
                }
            }
        }

        return (argVals.SelectMany(args => args).ToArray(), lastValue, copies);
    }

    private string NewStructTemp(TypeSymbol type)
    {
        var address = T();
        var ty = type.LlvmType;
        Name(address, EntryAlloca(ty));
        Store(ty, "zeroinitializer", address);
        _stmtStructTemps.Add((type, address));
        return address;
    }

    private void CopyStruct(TypeSymbol type, string destination, string source)
    {
        var ty = type.LlvmType;
        Call($"{type.Name}__copy", [new("ptr", destination), new("ptr", source)]);
    }

    private void ReleaseArgumentCopies(List<(TypeSymbol Type, string Addr)> copies)
    {
        for (var i = copies.Count - 1; i >= 0; i--)
        {
            var (type, address) = copies[i];
            DropStruct(type, address);
            _stmtStructTemps.Remove(copies[i]);
        }
    }

    private string EmitInAddress(BoundExpr value, List<string> pins)
    {
        if (value is BoundLocal or BoundParam or BoundFieldAccess or BoundIndex or BoundThis { Type.Kind: TypeKind.Struct }
            or BoundCall { Method.ReturnsManagedReference: true } or BoundChoice { IsRef: true })
        {
            return EmitManagedAddress(value, pins, allowCovariant: true);
        }

        var result = EmitR(value);
        if (value.Type.Kind == TypeKind.Struct)
        {
            return result;
        }

        TrackReferenceTemp(value, result);
        var address = T();
        var type = value.Type.LlvmType;
        Name(address, EntryAlloca(type));
        Store(type, result, address);
        return address;
    }

    private void TrackReferenceTemp(BoundExpr expression, string value)
    {
        if (expression.Type.IsReferenceType && !lifetime.IsBorrowed(expression) && !lifetime.IsArgumentMove(expression))
        {
            _stmtTemps.Add(value);
        }
    }

    // A struct method's this is an interior pointer into the caller's storage.
    private string EmitStructReceiver(BoundExpr receiver, List<string> pins)
    {
        if (receiver is BoundLocal or BoundParam or BoundFieldAccess or BoundIndex or BoundThis)
        {
            return EmitManagedAddress(receiver, pins);
        }

        return EmitR(receiver);
    }

    private string EmitNewObject(BoundNewObject n)
    {
        if (n.Type.Kind == TypeKind.Struct)
        {
            return EmitNewObjectValue(n);
        }

        var pins = BeginPins();
        var (argVals, _, copies) = n.Ctor == null
            ? (Array.Empty<Argument>(), "", new List<(TypeSymbol Type, string Addr)>())
            : EmitArguments(n.Arguments, n.Ctor.Parameters, pins);
        if (n.Type.HasExplicitStaticConstructor)
        {
            EmitTypeInitialiserCall(n.Type);
        }

        var obj = Call("arc_alloc", [new("ptr", $"@{n.Type.Name}__ti"), new("ptr", AllocationSiteOperand(n.Site))]);
        if (n.Ctor != null)
        {
            // While its constructor runs, the new object belongs to the
            // statement and is released if the constructor throws.
            var objIndex = _stmtTemps.Count;
            _stmtTemps.Add(obj);
            Argument[] args = [new("ptr", obj), ..argVals];
            Call(n.Ctor.MangledName, args);
            EmitPendingCheck();
            ReleaseArgumentCopies(copies);
            _stmtTemps.RemoveAt(objIndex);
        }

        EndPins(pins);
        return obj;
    }

    // Construct a struct into a fresh temporary blob and return its address.
    // The temporary is tracked so the enclosing statement drops its reference
    // fields once the value has been consumed.
    private string EmitNewObjectValue(BoundNewObject n)
    {
        var ty = n.Type.LlvmType;
        var temp = NewStructTemp(n.Type);

        if (n.Ctor != null)
        {
            var pins = BeginPins();
            var (argVals, _, copies) = EmitArguments(n.Arguments, n.Ctor.Parameters, pins);
            Argument[] args = [new("ptr", temp), ..argVals];
            Call(n.Ctor.MangledName, args);
            EmitPendingCheck();
            ReleaseArgumentCopies(copies);
            EndPins(pins);
        }

        return temp;
    }

    private string ArrayElementIdentity(TypeSymbol element)
    {
        if (_program.Reflection != null)
        {
            return ReflectionArrayDescriptor(element);
        }

        if (!_arrayElementIdentities.TryGetValue(element, out var identity))
        {
            identity = $"@arc.array.element.{_arrayElementIdentities.Count}";
            _arrayElementIdentities.Add(element, identity);
            DefineGlobal(identity, Type("i8"), Value("i8", "0"), isPrivate: true);
        }

        return identity;
    }

    private string EmitNewArray(BoundNewArray a)
    {
        var s64 = EmitArrayIndex(a.Size);
        var elementKind = a.ElementType.IsReferenceType ? 1 : a.ElementType.Kind == TypeKind.Struct ? 2 : 0;
        var elemTi = a.ElementType.Name != "object" && a.ElementType.Kind is TypeKind.Class or TypeKind.Struct
            ? $"@{a.ElementType.Name}__ti"
            : "null";
        var identity = ArrayElementIdentity(a.ElementType);
        string array;
        if (a.IsStackAllocated)
        {
            var size = Call("arc_stack_array_size", [new("i64", s64), new("i64", $"{Math.Max(8, a.ElementType.SlotSize)}")]);
            EmitPendingCheck();
            array = Alloca("i8", size, 8);
            Call("arc_stack_array_init", [new("ptr", array), new("i64", size), new("i64", s64), new("ptr", identity)]);
        }
        else
        {
            array = Call("arc_array_new", [new("i64", s64), new("i32", $"{elementKind}"), new("ptr", elemTi), new("ptr", identity), new("ptr", AllocationSiteOperand(a.Site))]);
            EmitPendingCheck();
        }
        if (a.Initializers.Count == 0)
        {
            return array;
        }

        var tracked = _stmtTemps.Count;
        _stmtTemps.Add(array);
        for (var i = 0; i < a.Initializers.Count; i++)
        {
            var element = EmitR(a.Initializers[i]);
            var address = ElemAddr(array, i.ToString(System.Globalization.CultureInfo.InvariantCulture),
                a.ElementType, checkBounds: false);
            if (a.ElementType.IsReferenceType)
            {
                Call("arc_assign_take", [new("ptr", address), new("ptr", element)]);
            }
            else if (a.ElementType.Kind == TypeKind.Struct)
            {
                CopyStruct(a.ElementType, address, element);
            }
            else
            {
                var type = a.ElementType.LlvmType;
                Store(type, element, address);
            }
        }

        UntrackInFlight(tracked);
        return array;
    }

    private string EmitArraySlice(BoundArraySlice slice)
    {
        var array = EmitR(slice.Receiver);
        TrackReferenceTemp(slice.Receiver, array);
        var start = EmitR(slice.Start);
        var length = EmitR(slice.Length);
        var wideLength = Cast(LLVMOpcode.LLVMSExt, "i32", length, "i64");
        var result = Call("arc_array_slice_new", [new("ptr", array), new("i64", wideLength), new("ptr", AllocationSiteOperand(slice.Site))]);

        var slot = T();
        Name(slot, EntryAlloca("i32"));
        Store("i32", "0", slot);
        var condition = L("slice.cond");
        var body = L("slice.body");
        var end = L("slice.end");
        Jump(condition);
        Label(condition);
        var index = Load("i32", slot);
        var more = Compare(LLVMIntPredicate.LLVMIntSLT, "i32", index, length);
        Branch(more, body, end);
        Label(body);
        var sourceIndex = Binary(LLVMOpcode.LLVMAdd, "i32", start, index);
        var element = slice.ElementType;
        var source = ElemAddr(array, Cast(LLVMOpcode.LLVMSExt, "i32", sourceIndex, "i64"), element, checkBounds: false);
        var destination = ElemAddr(result, Cast(LLVMOpcode.LLVMSExt, "i32", index, "i64"), element, checkBounds: false);
        if (element.Kind == TypeKind.Struct)
        {
            CopyStruct(element, destination, source);
        }
        else
        {
            var type = element.LlvmType;
            var value = Load(type, source);
            if (element.IsReferenceType)
            {
                Call("arc_store_strong", [new("ptr", destination), new("ptr", value)]);
            }
            else
            {
                Store(type, value, destination);
            }
        }

        var next = Binary(LLVMOpcode.LLVMAdd, "i32", index, "1");
        Store("i32", next, slot);
        Jump(condition);
        Label(end);
        return result;
    }

    private string EmitArrayIndex(BoundExpr index)
    {
        var value = EmitR(index);
        if (index.Type.LlvmType == "i64")
        {
            return value;
        }

        return Cast(index.Type.IsUnsignedInteger ? LLVMOpcode.LLVMZExt : LLVMOpcode.LLVMSExt, index.Type.LlvmType, value, "i64");
    }

    private string ElemAddr(string arr, string i64, TypeSymbol elem, bool checkBounds = true, bool forceBounds = false)
    {
        if (forceBounds || (checkBounds && _boundsChecks))
        {
            EmitBoundsCheck(arr, i64);
        }

        var mul = Binary(LLVMOpcode.LLVMMul, "i64", i64, $"{Math.Max(8, elem.SlotSize)}");
        var off = Binary(LLVMOpcode.LLVMAdd, "i64", mul, "48");
        var p = Gep("i8", arr, [new("i64", off)]);
        return p;
    }

    private void EmitBoundsCheck(string array, string index)
    {
        string lengthL = L("bounds"), failL = L("fail"), continueL = L("cont");
        Branch(Compare(LLVMIntPredicate.LLVMIntEQ, "ptr", array, "null"), failL, lengthL);
        Label(lengthL);
        // A length is never negative, so the unsigned test also rejects a negative index.
        Branch(Compare(LLVMIntPredicate.LLVMIntUGE, "i64", index, LoadLength(array)), failL, continueL);
        Label(failL);
        Call("arc_bounds_check", [new("ptr", array), new("i64", index)]);
        EmitUnwind();
        Label(continueL);
    }

    private string EmitIndexRead(BoundIndex ix)
    {
        var arr = EmitR(ix.Receiver);
        TrackReferenceTemp(ix.Receiver, arr);
        var idx = EmitArrayIndex(ix.Index);
        var addr = ElemAddr(arr, idx, ix.Type, forceBounds: ix.RequiresBoundsCheck);
        if (ix.Type.Kind == TypeKind.Struct)
        {
            return addr;
        }

        if (ix.Type.IsReferenceType)
        {
            return Call("arc_load_strong_container", [new("ptr", arr), new("ptr", addr)]);
        }

        return Load(ix.Type.LlvmType, addr);
    }

    private string EmitBinary(BoundBinary b)
    {
        switch (b.Kind)
        {
            case BinKind.BoolArith: return EmitIntegerArithmetic(b, 1);
            case BinKind.BoolCmp: return Compare(CmpOp(b.Op, false), "i1", EmitR(b.Left), EmitR(b.Right));
            case BinKind.IntArith: return EmitIntegerArithmetic(b, int.Parse(b.Left.Type.LlvmType.AsSpan(1)));
            case BinKind.LongArith: return EmitIntegerArithmetic(b, 64);
            case BinKind.FloatArith: return Binary(FloatArithOp(b.Op), "float", EmitR(b.Left), EmitR(b.Right));
            case BinKind.DoubleArith: return Binary(FloatArithOp(b.Op), "double", EmitR(b.Left), EmitR(b.Right));
            case BinKind.IntCmp: return Compare(CmpOp(b.Op, b.IsUnsigned), b.Left.Type.LlvmType, EmitR(b.Left), EmitR(b.Right));
            case BinKind.LongCmp: return Compare(CmpOp(b.Op, b.IsUnsigned), "i64", EmitR(b.Left), EmitR(b.Right));
            case BinKind.FloatCmp: return FloatCompare(FloatCmpOp(b.Op), "float", EmitR(b.Left), EmitR(b.Right));
            case BinKind.DoubleCmp: return FloatCompare(FloatCmpOp(b.Op), "double", EmitR(b.Left), EmitR(b.Right));
            case BinKind.StrEq:
            case BinKind.RefEq:
            {
                var l = EmitR(b.Left);
                TrackReferenceTemp(b.Left, l);

                var r = EmitR(b.Right);
                TrackReferenceTemp(b.Right, r);

                if (b.Kind == BinKind.StrEq)
                {
                    var equal = Call("arc_str_equal", [new("ptr", l), new("ptr", r)]);
                    return Compare(b.Op == OperatorKind.EqualsEquals ? LLVMIntPredicate.LLVMIntNE : LLVMIntPredicate.LLVMIntEQ, "i32", equal, "0");
                }

                return Compare(b.Op == OperatorKind.EqualsEquals ? LLVMIntPredicate.LLVMIntEQ : LLVMIntPredicate.LLVMIntNE, "ptr", l, r);
            }
            case BinKind.DelegateCombine:
            case BinKind.DelegateRemove:
            case BinKind.DelegateEq:
            {
                var l = EmitR(b.Left);
                TrackReferenceTemp(b.Left, l);
                var r = EmitR(b.Right);
                TrackReferenceTemp(b.Right, r);
                if (b.Kind == BinKind.DelegateEq)
                {
                    var equal = Call("arc_delegate_equal", [new("ptr", l), new("ptr", r)]);
                    return Compare(b.Op == OperatorKind.EqualsEquals ? LLVMIntPredicate.LLVMIntNE : LLVMIntPredicate.LLVMIntEQ, "i32", equal, "0");
                }

                var name = b.Kind == BinKind.DelegateCombine ? "arc_delegate_combine" : "arc_delegate_remove";
                return Call(name, [new("ptr", l), new("ptr", r)]);
            }
            case BinKind.BoolLogic: return EmitLogic(b);
            case BinKind.StrConcat: return EmitConcat(b);
            default: return "0";
        }
    }

    private string EmitIntegerArithmetic(BoundBinary b, int bits)
    {
        return EmitIntegerArithmetic(b.Op, b.IsUnsigned, bits, EmitR(b.Left), EmitR(b.Right), b.IsChecked);
    }

    private string EmitIntegerArithmetic(OperatorKind op, bool unsigned, int bits, string left, string right, bool isChecked = false)
    {
        if (isChecked && op is OperatorKind.Plus or OperatorKind.Minus or OperatorKind.Star)
        {
            var narrowType = $"i{bits}";
            var wideType = $"i{bits * 2}";
            var extend = unsigned ? LLVMOpcode.LLVMZExt : LLVMOpcode.LLVMSExt;
            var wideLeft = Cast(extend, narrowType, left, wideType);
            var wideRight = Cast(extend, narrowType, right, wideType);
            var wideResult = Binary(ArithOp(op, unsigned), wideType, wideLeft, wideRight);
            var result = Cast(LLVMOpcode.LLVMTrunc, wideType, wideResult, narrowType);
            var restored = Cast(extend, narrowType, result, wideType);
            EmitOverflowCheck(Compare(LLVMIntPredicate.LLVMIntNE, wideType, wideResult, restored));
            return result;
        }

        if (op is OperatorKind.LeftShift or OperatorKind.RightShift or OperatorKind.UnsignedRightShift)
        {
            right = Binary(LLVMOpcode.LLVMAnd, "i32", right, $"{bits - 1}");
            if (bits == 64)
            {
                right = Cast(LLVMOpcode.LLVMZExt, "i32", right, "i64");
            }
        }

        if (op is OperatorKind.Slash or OperatorKind.Percent && !IsSafeDivisor(right))
        {
            // Hardware division traps on zero and on the minimum value divided
            // by -1. The runtime turns both into exceptions.
            var type = $"i{bits}";
            var failed = Compare(LLVMIntPredicate.LLVMIntEQ, type, right, "0");
            if (!unsigned)
            {
                var minimum = bits == 64 ? long.MinValue : int.MinValue;
                var overflowed = Binary(LLVMOpcode.LLVMAnd, "i1",
                    Compare(LLVMIntPredicate.LLVMIntEQ, type, right, "-1"),
                    Compare(LLVMIntPredicate.LLVMIntEQ, type, left, $"{minimum}"));
                failed = Binary(LLVMOpcode.LLVMOr, "i1", failed, overflowed);
            }

            var widen = unsigned ? LLVMOpcode.LLVMZExt : LLVMOpcode.LLVMSExt;
            var wideLeft = bits == 64 ? left : Cast(widen, "i32", left, "i64");
            var wideRight = bits == 64 ? right : Cast(widen, "i32", right, "i64");
            EmitFailureCheck(failed, "arc_div_check",
                [new("i64", wideLeft), new("i64", wideRight), new("i32", $"{(unsigned ? 0 : bits)}")]);
        }

        return Binary(ArithOp(op, unsigned), $"i{bits}", left, right);
    }

    private void EmitOverflowCheck(string overflowed) =>
        EmitFailureCheck(overflowed, "arc_overflow_check", [new("i32", "1")]);

    // A literal divisor other than zero and -1 cannot fail.
    private static bool IsSafeDivisor(string operand) =>
        long.TryParse(operand, out var value) && value is not (0 or -1);

    private static LLVMOpcode ArithOp(OperatorKind op, bool unsigned) => op switch
    {
        OperatorKind.Plus => LLVMOpcode.LLVMAdd,
        OperatorKind.Minus => LLVMOpcode.LLVMSub,
        OperatorKind.Star => LLVMOpcode.LLVMMul,
        OperatorKind.Slash => unsigned ? LLVMOpcode.LLVMUDiv : LLVMOpcode.LLVMSDiv,
        OperatorKind.Percent => unsigned ? LLVMOpcode.LLVMURem : LLVMOpcode.LLVMSRem,
        OperatorKind.Amp => LLVMOpcode.LLVMAnd,
        OperatorKind.Pipe => LLVMOpcode.LLVMOr,
        OperatorKind.Caret => LLVMOpcode.LLVMXor,
        OperatorKind.LeftShift => LLVMOpcode.LLVMShl,
        OperatorKind.RightShift => unsigned ? LLVMOpcode.LLVMLShr : LLVMOpcode.LLVMAShr,
        OperatorKind.UnsignedRightShift => LLVMOpcode.LLVMLShr,
        _ => LLVMOpcode.LLVMAdd
    };

    private static LLVMOpcode FloatArithOp(OperatorKind op) => op switch
    {
        OperatorKind.Plus => LLVMOpcode.LLVMFAdd,
        OperatorKind.Minus => LLVMOpcode.LLVMFSub,
        OperatorKind.Star => LLVMOpcode.LLVMFMul,
        OperatorKind.Slash => LLVMOpcode.LLVMFDiv,
        OperatorKind.Percent => LLVMOpcode.LLVMFRem,
        _ => LLVMOpcode.LLVMFAdd
    };

    private static LLVMIntPredicate CmpOp(OperatorKind op, bool unsigned) => op switch
    {
        OperatorKind.EqualsEquals => LLVMIntPredicate.LLVMIntEQ,
        OperatorKind.BangEquals => LLVMIntPredicate.LLVMIntNE,
        OperatorKind.Less => unsigned ? LLVMIntPredicate.LLVMIntULT : LLVMIntPredicate.LLVMIntSLT,
        OperatorKind.LessEquals => unsigned ? LLVMIntPredicate.LLVMIntULE : LLVMIntPredicate.LLVMIntSLE,
        OperatorKind.Greater => unsigned ? LLVMIntPredicate.LLVMIntUGT : LLVMIntPredicate.LLVMIntSGT,
        OperatorKind.GreaterEquals => unsigned ? LLVMIntPredicate.LLVMIntUGE : LLVMIntPredicate.LLVMIntSGE,
        _ => LLVMIntPredicate.LLVMIntEQ
    };

    private static LLVMRealPredicate FloatCmpOp(OperatorKind op) => op switch
    {
        OperatorKind.EqualsEquals => LLVMRealPredicate.LLVMRealOEQ,
        OperatorKind.BangEquals => LLVMRealPredicate.LLVMRealUNE,
        OperatorKind.Less => LLVMRealPredicate.LLVMRealOLT,
        OperatorKind.LessEquals => LLVMRealPredicate.LLVMRealOLE,
        OperatorKind.Greater => LLVMRealPredicate.LLVMRealOGT,
        OperatorKind.GreaterEquals => LLVMRealPredicate.LLVMRealOGE,
        _ => LLVMRealPredicate.LLVMRealOEQ
    };

    private string EmitLogic(BoundBinary b)
    {
        var l = EmitR(b.Left);
        var lhsBlock = _block;
        string rhsL = L("logic.rhs"), endL = L("logic.end");
        if (b.Op == OperatorKind.AmpAmp)
        {
            Branch(l, $"{rhsL}", $"{endL}");
        }
        else
        {
            Branch(l, $"{endL}", $"{rhsL}");
        }

        Label(rhsL);
        var mark = _stmtTemps.Count;
        var structMark = _stmtStructTemps.Count;
        var r = EmitR(b.Right);
        var rhsBlock = _block;
        Jump(endL);
        Label(endL);
        // A skipped operand contributes no owned temporary to the statement.
        for (var i = mark; i < _stmtTemps.Count; i++)
        {
            _stmtTemps[i] = Phi("ptr", [("null", lhsBlock), (_stmtTemps[i], rhsBlock)]);
        }

        for (var i = structMark; i < _stmtStructTemps.Count; i++)
        {
            var (type, addr) = _stmtStructTemps[i];
            _stmtStructTemps[i] = (type, Phi("ptr", [("null", lhsBlock), (addr, rhsBlock)]));
        }

        return Phi("i1", [(l, lhsBlock), (r, rhsBlock)]);
    }

    private string EmitConcat(BoundBinary b)
    {
        // The left operand is tracked before the right one is evaluated, which
        // can throw.
        var l = EmitStringOperand(b.Left);
        _stmtTemps.Add(l);
        var r = EmitStringOperand(b.Right);
        _stmtTemps.Add(r);
        return Call("arc_str_concat", [new("ptr", l), new("ptr", r)]);
    }

    private string EmitStringOperand(BoundExpr e)
    {
        if (e.Type.Kind == TypeKind.String)
        {
            return EmitR(e);
        }

        var v = EmitR(e);
        if (e.Type.LlvmType == "i1")
        {
            return Call("arc_str_from_bool", [new("i32", ZeroExtendBool(v))]);
        }

        if (e.Type.Name == "char")
        {
            return Call("arc_str_from_char", [new("i32", v)]);
        }

        if (e.Type.LlvmType == "i64")
        {
            var convert = e.Type.IsUnsignedInteger ? "arc_str_from_uint" : "arc_str_from_int";
            return Call(convert, [new("i64", v)]);
        }

        if (e.Type.LlvmType == "i32")
        {
            var x = Cast(e.Type.IsUnsignedInteger ? LLVMOpcode.LLVMZExt : LLVMOpcode.LLVMSExt, "i32", v, "i64");
            return Call("arc_str_from_int", [new("i64", x)]);
        }

        if (e.Type.LlvmType is "i8" or "i16")
        {
            var x = Cast(e.Type.IsUnsignedInteger ? LLVMOpcode.LLVMZExt : LLVMOpcode.LLVMSExt, e.Type.LlvmType, v, "i64");
            return Call("arc_str_from_int", [new("i64", x)]);
        }

        if (e.Type.LlvmType == "float")
        {
            return Call("arc_str_from_float", [new("float", v)]);
        }

        if (e.Type.LlvmType == "double")
        {
            return Call("arc_str_from_double", [new("double", v)]);
        }

        if (e.Type.IsReferenceType)
        {
            return v;
        }

        return Call("arc_str_from_int", [new("i64", "0")]);
    }

    private string EmitUnary(BoundUnary u)
    {
        var v = EmitR(u.Operand);
        if (u.Op == OperatorKind.Bang)
        {
            return Binary(LLVMOpcode.LLVMXor, "i1", v, "true");
        }

        if (u.Op == OperatorKind.Tilde)
        {
            return Binary(LLVMOpcode.LLVMXor, u.Type.LlvmType, v, "-1");
        }

        if (u.Type.LlvmType is "float" or "double")
        {
            return FloatNegate(u.Type.LlvmType, v);
        }

        return EmitIntegerArithmetic(OperatorKind.Minus, u.Type.IsUnsignedInteger,
            int.Parse(u.Type.LlvmType.AsSpan(1)), "0", v, u.IsChecked);
    }

    private string EmitOperatorUpdate(BoundOperatorUpdate update)
    {
        var type = update.Type;
        var pins = BeginPins();
        string? array = null;
        string? index = null;
        string address;
        if (update.Target is BoundIndex element && type.IsReferenceType)
        {
            array = EmitR(element.Receiver);
            _stmtTemps.Add(array);
            PinOwner(pins, array);
            index = EmitArrayIndex(element.Index);
            address = ElemAddr(array, index, element.Type);
        }
        else
        {
            address = EmitManagedAddress(update.Target, pins);
        }

        string before;
        if (type.Kind == TypeKind.Struct)
        {
            before = NewStructTemp(type);
            CopyStruct(type, before, address);
        }
        else
        {
            before = EmitManagedSlotRead(address, type, pins.Count == 0 ? "null" : pins[0]);
            if (type.IsReferenceType)
            {
                _stmtTemps.Add(before);
            }
        }

        _patternInputs.Add(update.Input, before);
        var after = EmitR(update.Result);
        _patternInputs.Remove(update.Input);
        var result = update.IsPostfix ? before : after;
        if (type.IsReferenceType)
        {
            if (array != null && index != null)
            {
                var pending = _stmtTemps.Count;
                _stmtTemps.Add(after);
                Call("arc_array_store_check", [new("ptr", array), new("i64", index), new("ptr", after)]);
                EmitPendingCheck();
                UntrackInFlight(pending);
            }

            Call("arc_retain", [new("ptr", result)]);
            Call("arc_assign_take_container", [new("ptr", pins.Count == 0 ? "null" : pins[0]), new("ptr", address), new("ptr", after)]);
        }
        else if (type.Kind == TypeKind.Struct)
        {
            CopyStruct(type, address, after);
        }
        else
        {
            Store(type.LlvmType, after, address);
        }

        EndPins(pins);
        return result;
    }

    private string EmitStringCompound(BoundStringCompound compound)
    {
        var pins = BeginPins();
        var address = EmitManagedAddress(compound.Target, pins);
        var left = EmitManagedSlotRead(address, compound.Type, pins.Count == 0 ? "null" : pins[0]);
        _stmtTemps.Add(left);
        var right = EmitStringOperand(compound.Right);
        _stmtTemps.Add(right);
        var result = Call("arc_str_concat", [new("ptr", left), new("ptr", right)]);
        Call("arc_retain", [new("ptr", result)]);
        Call("arc_assign_take_container", [new("ptr", pins.Count == 0 ? "null" : pins[0]), new("ptr", address), new("ptr", result)]);
        EndPins(pins);
        return result;
    }

    private string EmitDelegateCompound(BoundDelegateCompound compound)
    {
        var pins = BeginPins();
        var address = EmitManagedAddress(compound.Target, pins);
        var left = EmitManagedSlotRead(address, compound.Type, pins.Count == 0 ? "null" : pins[0]);
        _stmtTemps.Add(left);
        var right = EmitR(compound.Right);
        TrackReferenceTemp(compound.Right, right);
        var name = compound.IsRemove ? "arc_delegate_remove" : "arc_delegate_combine";
        var result = Call(name, [new("ptr", left), new("ptr", right)]);
        Call("arc_retain", [new("ptr", result)]);
        Call("arc_assign_take_container", [new("ptr", pins.Count == 0 ? "null" : pins[0]), new("ptr", address), new("ptr", result)]);
        EndPins(pins);
        return result;
    }

    private string EmitNumericCompound(BoundNumericCompound compound)
    {
        var pins = BeginPins();
        var address = EmitManagedAddress(compound.Target, pins);
        var storage = compound.Type;
        var operation = compound.OperationType;
        var before = Load(storage.LlvmType, address);
        var left = EmitNumericConversion(before, storage, operation);
        var right = EmitR(compound.Right);
        if (compound.Op is not (OperatorKind.LeftShift or OperatorKind.RightShift or OperatorKind.UnsignedRightShift))
        {
            right = EmitNumericConversion(right, compound.Right.Type, operation);
        }
        var combined = operation.IsFloat
            ? Binary(FloatArithOp(compound.Op), operation.LlvmType, left, right)
            : EmitIntegerArithmetic(compound.Op, operation.IsUnsignedInteger,
                int.Parse(operation.LlvmType.AsSpan(1)), left, right, compound.IsChecked);
        var after = EmitNumericConversion(combined, operation, storage, compound.IsChecked);

        Store(storage.LlvmType, after, address);
        EndPins(pins);
        return after;
    }

    private string EmitIncrement(BoundIncrement increment)
    {
        var pins = BeginPins();
        var address = EmitManagedAddress(increment.Target, pins);
        var type = increment.Type.LlvmType;
        var before = Load(type, address);
        var op = increment.IsDecrement ? OperatorKind.Minus : OperatorKind.Plus;
        var after = type is "float" or "double"
            ? Binary(FloatArithOp(op), type, before, "1.0")
            : EmitIntegerArithmetic(op, increment.Type.IsUnsignedInteger,
                int.Parse(type.AsSpan(1)), before, "1", increment.IsChecked);
        if (increment.Type.Name == "char")
        {
            if (increment.IsChecked)
            {
                EmitOverflowCheck(Compare(LLVMIntPredicate.LLVMIntUGT, "i32", after, "65535"));
            }

            after = Binary(LLVMOpcode.LLVMAnd, "i32", after, "65535");
        }

        Store(type, after, address);
        EndPins(pins);
        return increment.IsPostfix ? before : after;
    }

    private string EmitAssign(BoundAssign a)
    {
        if (a.RebindsReference && a.Target is BoundLocal { Symbol.ManagedOwner: { } localOwner } local)
        {
            var pins = BeginPins();
            var address = EmitManagedAddress(a.Value, pins, allowCovariant: local.Symbol.IsReadOnlyAlias);
            var owner = pins.Count == 0 ? "null" : pins[0];
            Store("ptr", address, _localSlot[local.Symbol.Id]);
            Call("arc_store_strong", [new("ptr", _localSlot[localOwner.Id]), new("ptr", owner)]);
            EndPins(pins);
            return EmitManagedSlotRead(address, a.Type, owner);
        }

        if (a.RebindsReference && a.Target is BoundFieldAccess field)
        {
            var slot = RefFieldSlot(field);
            var pins = BeginPins();
            var address = EmitManagedAddress(a.Value, pins, allowCovariant: field.Field.IsReadOnlyManagedReference);
            var owner = pins.Count == 0 ? "null" : pins[0];
            var rawAddress = address;
            var addressSlot = Gep("%ManagedRef", slot, [new("i32", "0"), new("i32", "0")]);
            var ownerSlot = Gep("%ManagedRef", slot, [new("i32", "0"), new("i32", "1")]);
            Store("ptr", rawAddress, addressSlot);
            Call("arc_store_strong", [new("ptr", ownerSlot), new("ptr", owner)]);
            EndPins(pins);
            return EmitManagedSlotRead(address, a.Type, owner);
        }

        if (a.Target is BoundCall { Method.ReturnsManagedReference: true }
            or BoundFieldAccess { Field.IsManagedReference: true } or BoundChoice { IsRef: true })
        {
            var pins = BeginPins();
            var slot = EmitManagedAddress(a.Target, pins);
            var valueToStore = EmitR(a.Value);
            if (a.Type.Kind == TypeKind.Struct)
            {
                CopyStruct(a.Type, slot, valueToStore);
            }
            else if (a.Type.IsReferenceType)
            {
                Call("arc_retain", [new("ptr", valueToStore)]);
                Call("arc_assign_take_container", [new("ptr", pins.Count == 0 ? "null" : pins[0]), new("ptr", slot), new("ptr", valueToStore)]);
            }
            else
            {
                Store(a.Type.LlvmType, valueToStore, slot);
            }

            EndPins(pins);
            return valueToStore;
        }

        if (a.Type.Kind == TypeKind.Struct)
        {
            return EmitStructAssign(a);
        }

        var value = EmitR(a.Value);

        // Evaluating a field or element target can throw, and the value is an
        // owned reference that nothing else tracks yet.
        var inFlight = -1;
        if (a.Type.IsReferenceType && a.Target is BoundFieldAccess or BoundIndex)
        {
            inFlight = _stmtTemps.Count;
            _stmtTemps.Add(value);
        }

        switch (a.Target)
        {
            case BoundLocal { Symbol.ManagedOwner: not null } alias:
                var address = AliasAddress(alias);
                if (alias.Type.IsReferenceType)
                {
                    Call("arc_retain", [new("ptr", value)]);
                    Call("arc_assign_take_container", [new("ptr", Load("ptr", _localSlot[alias.Symbol.ManagedOwner.Id])), new("ptr", address), new("ptr", value)]);
                }
                else
                {
                    Store(alias.Type.LlvmType, value, address);
                }
                return value;
            case BoundLocal lo:
                if (lo.Type.IsReferenceType)
                {
                    Call("arc_retain", [new("ptr", value)]);
                    Call("arc_assign_take", [new("ptr", _localSlot[lo.Symbol.Id]), new("ptr", value)]);
                }
                else
                {
                    Store(lo.Type.LlvmType, value, _localSlot[lo.Symbol.Id]);
                }

                return value;
            case BoundParam p:
            {
                string addr;
                if (p.ByRef)
                {
                    addr = Load("ptr", $"%arg{p.Symbol.Index}");
                }
                else
                {
                    addr = $"%arg{p.Symbol.Index}";
                }

                if (p.Type.IsReferenceType)
                {
                    var pp = addr;
                    Call("arc_retain", [new("ptr", value)]);
                    Call("arc_assign_take_container", [new("ptr", p.ByRef ? $"%a{p.Symbol.Index}.owner" : "null"), new("ptr", pp), new("ptr", value)]);
                }
                else
                {
                    Store(p.Type.LlvmType, value, addr);
                }

                return value;
            }
            case BoundFieldAccess fa:
                return EmitFieldStore(fa, value, inFlight);
            case BoundIndex ix:
            {
                var arr = EmitR(ix.Receiver);
                _stmtTemps.Add(arr);
                var idx = EmitArrayIndex(ix.Index);
                if (ix.Type.IsReferenceType)
                {
                    Call("arc_array_store_check", [new("ptr", arr), new("i64", idx), new("ptr", value)]);
                    EmitPendingCheck();
                    var addr = ElemAddr(arr, idx, ix.Type, checkBounds: false);
                    var pp = addr;
                    UntrackInFlight(inFlight);
                    Call("arc_retain", [new("ptr", value)]);
                    Call("arc_assign_take_container", [new("ptr", arr), new("ptr", pp), new("ptr", value)]);
                }
                else
                {
                    var addr = ElemAddr(arr, idx, ix.Type, forceBounds: ix.RequiresBoundsCheck);
                    Store(ix.Type.LlvmType, value, addr);
                }

                return value;
            }
        }

        return value;
    }

    // Struct assignment gives value semantics: copy into the target's storage.
    // The source is a borrow (a local, field, parameter) or a fresh temporary
    // tracked in _stmtStructTemps, which the enclosing statement drops.
    private string EmitStructAssign(BoundAssign a)
    {
        var ty = a.Type.LlvmType;
        var src = EmitR(a.Value);
        string dst;
        switch (a.Target)
        {
            case BoundLocal { Symbol.ManagedOwner: not null } alias:
            {
                dst = AliasAddress(alias);
                var aliasOwner = Load("ptr", _localSlot[alias.Symbol.ManagedOwner.Id]);
                Call("arc_publish_struct_if_shared", [new("ptr", aliasOwner), new("ptr", src), new("ptr", $"@{a.Type.Name}__ti")]);
                break;
            }
            case BoundLocal lo:
                dst = _localSlot[lo.Symbol.Id];
                break;
            case BoundParam p:
                dst = p.ByRef ? Load("ptr", $"%arg{p.Symbol.Index}") : $"%a{p.Symbol.Index}";
                break;
            case BoundFieldAccess fa:
            {
                if (fa.Field.IsStatic)
                {
                    dst = StaticFieldAddress(fa.Field);
                    Call("arc_publish_static_struct", [new("ptr", src), new("ptr", $"@{a.Type.Name}__ti")]);
                }
                else
                {
                    var receiver = fa.Receiver!;
                    var recv = EmitR(receiver);
                    if (receiver.Type.IsReferenceType)
                    {
                        _stmtTemps.Add(recv);
                        EmitNullCheck(receiver, recv);
                        Call("arc_publish_struct_if_shared", [new("ptr", recv), new("ptr", src), new("ptr", $"@{a.Type.Name}__ti")]);
                    }

                    dst = FieldAddr(recv, receiver.Type, fa.Field);
                }

                break;
            }
            case BoundIndex index:
            {
                var arr = EmitR(index.Receiver);
                _stmtTemps.Add(arr);
                var idx = EmitArrayIndex(index.Index);
                dst = ElemAddr(arr, idx, index.Type, forceBounds: index.RequiresBoundsCheck);
                Call("arc_publish_struct_if_shared", [new("ptr", arr), new("ptr", src), new("ptr", $"@{a.Type.Name}__ti")]);
                break;
            }
            default:
                dst = "null";
                break;
        }

        Call($"{a.Type.Name}__copy", [new("ptr", dst), new("ptr", src)]);
        return src;
    }

    private void UntrackInFlight(int index)
    {
        if (index >= 0)
        {
            _stmtTemps.RemoveAt(index);
        }
    }

    private string EmitFieldStore(BoundFieldAccess fa, string value, int inFlight)
    {
        string addr;
        string? container = null;
        if (fa.Field.IsStatic)
        {
            addr = StaticFieldAddress(fa.Field);
        }
        else
        {
            var receiver = fa.Receiver!;
            var recv = EmitR(receiver);
            if (receiver.Type.IsReferenceType)
            {
                _stmtTemps.Add(recv);
                container = recv;
            }

            EmitNullCheck(receiver, recv);
            addr = FieldAddr(recv, receiver.Type, fa.Field);
        }

        // No check point follows, so the caller owns the value again.
        UntrackInFlight(inFlight);

        if (fa.Field.Type.Kind == TypeKind.Struct)
        {
            if (fa.Field.IsStatic)
            {
                Call("arc_publish_static_struct", [new("ptr", value), new("ptr", $"@{fa.Field.Type.Name}__ti")]);
            }
            else if (container != null)
            {
                Call("arc_publish_struct_if_shared", [new("ptr", container), new("ptr", value), new("ptr", $"@{fa.Field.Type.Name}__ti")]);
            }

            Call($"{fa.Field.Type.Name}__copy", [new("ptr", addr), new("ptr", value)]);
            return value;
        }

        var ty = fa.Field.Type.LlvmType;
        if (fa.Field.IsWeak)
        {
            var pp = addr;
            if (fa.Field.IsStatic)
            {
                Call("arc_store_weak_static", [new("ptr", pp), new("ptr", value)]);
            }
            else if (container != null)
            {
                Call("arc_store_weak_container", [new("ptr", container), new("ptr", pp), new("ptr", value)]);
            }
            else
            {
                Call("arc_store_weak", [new("ptr", pp), new("ptr", value)]);
            }

            return value;
        }

        if (fa.Field.Type.IsReferenceType)
        {
            var pp = addr;
            Call("arc_retain", [new("ptr", value)]);
            if (fa.Field.IsStatic)
            {
                Call("arc_assign_take_static", [new("ptr", pp), new("ptr", value)]);
            }
            else if (container != null)
            {
                Call("arc_assign_take_container", [new("ptr", container), new("ptr", pp), new("ptr", value)]);
            }
            else
            {
                Call("arc_assign_take", [new("ptr", pp), new("ptr", value)]);
            }

            return value;
        }

        Store(ty, value, addr);
        return value;
    }

    private string EmitConversion(BoundConversion cv)
    {
        var v = EmitR(cv.Operand);
        var from = cv.Operand.Type;
        var to = cv.Type;
        if (from.IsReferenceType && to.IsReferenceType)
        {
            if (cv.CastCheck)
            {
                // The operand is an owned value that nothing tracks yet, so the
                // unwind path has to release it.
                Call("arc_cast_check", [new("ptr", v), new("ptr", $"@{to.Name}__ti")]);
                EmitPendingCheck(new[] { v });
            }

            return v;
        }

        return EmitNumericConversion(v, from, to, cv.IsChecked);
    }

    private string EmitNumericConversion(string v, TypeSymbol from, TypeSymbol to, bool isChecked = false)
    {
        if (isChecked && from != to && to.IsInteger)
        {
            EmitCheckedConversion(v, from, to);
        }

        // integer extension/truncation
        if (from.IsInteger && to.IsInteger)
        {
            var fromBits = int.Parse(from.LlvmType.TrimStart('i'));
            var toBits = int.Parse(to.LlvmType.TrimStart('i'));
            if (to.Name == "char" && from.Name != "char")
            {
                var narrow = fromBits switch
                {
                    > 16 => Cast(LLVMOpcode.LLVMTrunc, from.LlvmType, v, "i16"),
                    < 16 => Cast(from.IsUnsignedInteger ? LLVMOpcode.LLVMZExt : LLVMOpcode.LLVMSExt, from.LlvmType, v, "i16"),
                    _ => v
                };
                return Cast(LLVMOpcode.LLVMZExt, "i16", narrow, "i32");
            }

            if (fromBits < toBits)
            {
                return Cast(from.IsUnsignedInteger ? LLVMOpcode.LLVMZExt : LLVMOpcode.LLVMSExt, from.LlvmType, v, to.LlvmType);
            }

            if (fromBits > toBits)
            {
                return Cast(LLVMOpcode.LLVMTrunc, from.LlvmType, v, to.LlvmType);
            }

            return v; // same-width reinterpretation (e.g., int <-> uint)
        }

        // integer -> floating point
        if (from.IsInteger && to.IsFloat)
        {
            var op = from.IsUnsignedInteger ? LLVMOpcode.LLVMUIToFP : LLVMOpcode.LLVMSIToFP;
            return Cast(op, from.LlvmType, v, to.LlvmType);
        }

        // floating point -> integer
        if (from.IsFloat && to.IsInteger)
        {
            var op = to.IsUnsignedInteger || to.Name == "char" ? LLVMOpcode.LLVMFPToUI : LLVMOpcode.LLVMFPToSI;
            return Cast(op, from.LlvmType, v, to.LlvmType);
        }

        // float <-> double
        if (from.LlvmType == "float" && to.LlvmType == "double")
        {
            return Cast(LLVMOpcode.LLVMFPExt, "float", v, "double");
        }

        if (from.LlvmType == "double" && to.LlvmType == "float")
        {
            return Cast(LLVMOpcode.LLVMFPTrunc, "double", v, "float");
        }

        return v;
    }

    private void EmitCheckedConversion(string value, TypeSymbol from, TypeSymbol to)
    {
        var unsigned = to.IsUnsignedInteger || to.Name == "char";
        var bits = to.Name == "char" ? 16 : int.Parse(to.LlvmType.AsSpan(1));
        if (from.IsInteger)
        {
            var sourceExtend = from.IsUnsignedInteger || from.Name == "char" ? LLVMOpcode.LLVMZExt : LLVMOpcode.LLVMSExt;
            var destinationExtend = unsigned ? LLVMOpcode.LLVMZExt : LLVMOpcode.LLVMSExt;
            var wide = Cast(sourceExtend, from.LlvmType, value, "i128");
            var narrow = Cast(LLVMOpcode.LLVMTrunc, "i128", wide, $"i{bits}");
            var restored = Cast(destinationExtend, $"i{bits}", narrow, "i128");
            EmitOverflowCheck(Compare(LLVMIntPredicate.LLVMIntNE, "i128", wide, restored));
        }
        else if (from.IsFloat)
        {
            var type = from.LlvmType;
            var intrinsic = type == "float" ? "f32" : "f64";
            var truncated = Call($"llvm.trunc.{intrinsic}", [new(type, value)]);
            var bound = Math.ScaleB(1.0, unsigned ? bits : bits - 1);
            var lower = unsigned ? 0.0 : -bound;
            var min = FormatFloatConstant(lower);
            var max = FormatFloatConstant(bound);
            var aboveMin = FloatCompare(LLVMRealPredicate.LLVMRealOGE, type, truncated, min);
            var belowMax = FloatCompare(LLVMRealPredicate.LLVMRealOLT, type, truncated, max);
            var inRange = Binary(LLVMOpcode.LLVMAnd, "i1", aboveMin, belowMax);
            EmitOverflowCheck(Binary(LLVMOpcode.LLVMXor, "i1", inRange, "true"));
        }
    }

    private string EmitChoice(BoundChoice choice)
    {
        var test = EmitR(choice.Condition);
        var result = choice.Type.Kind == TypeKind.Struct ? NewStructTemp(choice.Type) : null;
        var trueLabel = L("choice.true");
        var falseLabel = L("choice.false");
        var end = L("choice.end");
        Branch(test, trueLabel, falseLabel);

        var incoming = new List<(string Value, string Label, List<string> References, List<(TypeSymbol Type, string Addr)> Structs)>();
        void EmitArm(string label, BoundExpr arm)
        {
            Label(label);
            var armMark = _stmtTemps.Count;
            var armStructMark = _stmtStructTemps.Count;
            var value = EmitR(arm);
            if (_terminated)
            {
                _stmtTemps.RemoveRange(armMark, _stmtTemps.Count - armMark);
                _stmtStructTemps.RemoveRange(armStructMark, _stmtStructTemps.Count - armStructMark);
                return;
            }

            if (result != null)
            {
                CopyStruct(choice.Type, result, value);
            }

            var references = _stmtTemps.GetRange(armMark, _stmtTemps.Count - armMark);
            var structs = _stmtStructTemps.GetRange(armStructMark, _stmtStructTemps.Count - armStructMark);
            _stmtTemps.RemoveRange(armMark, references.Count);
            _stmtStructTemps.RemoveRange(armStructMark, structs.Count);
            incoming.Add((value, _block, references, structs));
            Jump(end);
        }

        EmitArm(trueLabel, choice.WhenTrue);
        EmitArm(falseLabel, choice.WhenFalse);
        Label(end);
        if (incoming.Count == 0)
        {
            Unreachable();
            return "undef";
        }

        for (var i = 0; i < incoming.Count; i++)
        {
            var arm = incoming[i];
            string MergeTemp(string type, string value) => incoming.Count == 1
                ? value
                : Phi(type, [(value, arm.Label), ("null", $"{incoming[1 - i].Label}")]);

            foreach (var reference in arm.References)
            {
                _stmtTemps.Add(MergeTemp("ptr", reference));
            }

            foreach (var (type, address) in arm.Structs)
            {
                _stmtStructTemps.Add((type, MergeTemp("ptr", address)));
            }
        }

        if (result != null)
        {
            return result;
        }

        return incoming.Count == 1
            ? incoming[0].Value
            : Phi(choice.Type.LlvmType, incoming.Select(arm => (arm.Value, arm.Label)).ToArray());
    }

    private string EmitSwitchFailure(BoundSwitchFailure failure)
    {
        var exception = EmitR(failure.Exception);
        Call("arc_throw", [new("ptr", exception)]);
        EmitPendingCheck();
        Unreachable();
        return "undef";
    }

    private string EmitSequence(BoundSequence sequence)
    {
        foreach (var effect in sequence.Effects)
        {
            var value = EmitR(effect);
            if (effect.Type.IsReferenceType)
            {
                _stmtTemps.Add(value);
            }
        }

        return EmitR(sequence.Value);
    }

    private string EmitPatternTest(BoundPatternTest pattern)
    {
        _patternInputs.Add(pattern.Input, CapturePatternInput(pattern.Value));
        var matched = EmitR(pattern.Test);
        _patternInputs.Remove(pattern.Input);
        return matched;
    }

    private string CapturePatternInput(BoundExpr expression)
    {
        var value = EmitR(expression);
        TrackReferenceTemp(expression, value);
        if (expression.Type.Kind != TypeKind.Struct)
        {
            return value;
        }

        var copy = NewStructTemp(expression.Type);
        CopyStruct(expression.Type, copy, value);
        return copy;
    }

    private string EmitPatternInput(BoundPatternInput input)
    {
        var value = _patternInputs[input];
        if (input.Type.IsReferenceType)
        {
            Call("arc_retain", [new("ptr", value)]);
        }

        return value;
    }

    private string EmitPatternBinding(BoundPatternBinding binding)
    {
        var matched = EmitR(binding.Test);
        var assign = L("pattern.bind");
        var end = L("pattern.end");
        Branch(matched, assign, end);
        Label(assign);
        EmitLocalDecl(new BoundLocalDecl { Symbol = binding.Local, Initializer = binding.Value });
        Jump(end);
        Label(end);
        return matched;
    }

    private string EmitUnbox(BoundUnbox unbox)
    {
        var value = EmitR(unbox.Operand);
        TrackReferenceTemp(unbox.Operand, value);
        EmitNullCheck(unbox.Operand, value);
        var field = unbox.BoxedValue;
        Call("arc_cast_check", [new("ptr", value), new("ptr", $"@{field.Owner.Name}__ti")]);
        EmitPendingCheck();
        var source = FieldAddr(value, field.Owner, field);
        var copy = NewStructTemp(unbox.Type);
        CopyStruct(unbox.Type, copy, source);
        return copy;
    }

    private string EmitIdentityHash(BoundIdentityHash identity)
    {
        var value = EmitR(identity.Operand);
        TrackReferenceTemp(identity.Operand, value);
        return Call("arc_identity_hash", [new("ptr", value)]);
    }

    private string EmitIs(BoundIs i)
    {
        var v = EmitR(i.Operand);
        TrackReferenceTemp(i.Operand, v);
        var r = i.TestType.Kind == TypeKind.Interface
            ? Call("arc_has_interface", [new("ptr", v), new("i64", $"{i.TestType.InterfaceTestSlot}")])
            : Call("arc_is_instance", [new("ptr", v), new("ptr", $"@{i.TestType.Name}__ti")]);
        return Compare(LLVMIntPredicate.LLVMIntNE, "i32", r, "0");
    }

    private string EmitSameType(BoundSameType same)
    {
        var left = EmitR(same.Left);
        TrackReferenceTemp(same.Left, left);
        var right = EmitR(same.Right);
        TrackReferenceTemp(same.Right, right);
        return Compare(LLVMIntPredicate.LLVMIntEQ, "ptr", LoadTypeInfo(left), LoadTypeInfo(right));
    }

    // A decimal is passed to the runtime by address. The runtime raises through
    // arc_raise like the other checks, so every operation that can fail is
    // followed by a pending-exception check.
    private string EmitDecimalOp(BoundDecimalOp op)
    {
        string AddressOf(BoundExpr argument)
        {
            var value = EmitR(argument);
            return value;
        }

        string NewResult(out string bytes)
        {
            var temp = NewStructTemp(op.Type);
            bytes = temp;
            return temp;
        }

        string result;
        switch (op.Op)
        {
            case DecimalOp.Constant:
            {
                result = NewResult(out var bytes);
                Call("arc_dec_set", [new("ptr", bytes), new("i64", $"{op.Low}"), new("i64", $"{op.High}")]);
                return result;
            }

            case DecimalOp.Add or DecimalOp.Subtract or DecimalOp.Multiply or DecimalOp.Divide or DecimalOp.Remainder:
            {
                var function = op.Op switch
                {
                    DecimalOp.Add => "arc_dec_add",
                    DecimalOp.Subtract => "arc_dec_sub",
                    DecimalOp.Multiply => "arc_dec_mul",
                    DecimalOp.Divide => "arc_dec_div",
                    _ => "arc_dec_rem"
                };
                var left = AddressOf(op.Arguments[0]);
                var right = AddressOf(op.Arguments[1]);
                result = NewResult(out var bytes);
                Call(function, [new("ptr", left), new("ptr", right), new("ptr", bytes)]);
                EmitPendingCheck();
                return result;
            }

            case DecimalOp.Negate:
            {
                var operand = AddressOf(op.Arguments[0]);
                result = NewResult(out var bytes);
                Call("arc_dec_neg", [new("ptr", operand), new("ptr", bytes)]);
                return result;
            }

            case DecimalOp.Compare:
            {
                var left = AddressOf(op.Arguments[0]);
                var right = AddressOf(op.Arguments[1]);
                return Call("arc_dec_cmp", [new("ptr", left), new("ptr", right)]);
            }

            case DecimalOp.FromInteger or DecimalOp.FromUnsigned or DecimalOp.FromDouble:
            {
                var argument = EmitR(op.Arguments[0]);
                result = NewResult(out var bytes);
                var (function, type) = op.Op switch
                {
                    DecimalOp.FromInteger => ("arc_dec_from_i64", "i64"),
                    DecimalOp.FromUnsigned => ("arc_dec_from_u64", "i64"),
                    _ => ("arc_dec_from_double", "double")
                };
                Call(function, [new(type, argument), new("ptr", bytes)]);
                EmitPendingCheck();
                return result;
            }

            case DecimalOp.ToInteger:
            {
                var operand = AddressOf(op.Arguments[0]);
                var value = Call("arc_dec_to_i64", [new("ptr", operand), new("i64", $"{op.Low}"), new("i64", $"{op.High}")]);
                EmitPendingCheck();
                return value;
            }

            case DecimalOp.ToUnsigned:
            {
                var operand = AddressOf(op.Arguments[0]);
                var value = Call("arc_dec_to_u64", [new("ptr", operand)]);
                EmitPendingCheck();
                return value;
            }

            case DecimalOp.ToDouble:
            {
                var operand = AddressOf(op.Arguments[0]);
                return Call("arc_dec_to_double", [new("ptr", operand)]);
            }

            default:
            {
                var operand = AddressOf(op.Arguments[0]);
                return Call("arc_dec_to_str", [new("ptr", operand)]);
            }
        }
    }
    private string LoadTypeInfo(string objectPointer)
    {
        var address = Gep("i8", objectPointer, [new("i64", "16")]);
        var typed = address;
        return Load("ptr", typed);
    }

    private string EmitAs(BoundAs a)
    {
        var v = EmitR(a.Operand);
        if (a.Operand.Type.IsReferenceType)
        {
            _stmtTemps.Add(v);
        }

        var r = Call("arc_is_instance", [new("ptr", v), new("ptr", $"@{a.TestType.Name}__ti")]);
        var ok = Compare(LLVMIntPredicate.LLVMIntNE, "i32", r, "0");
        var result = Select(ok, "ptr", v, "null");
        // The operand's retain is already scheduled for statement cleanup.
        Call("arc_retain", [new("ptr", result)]);
        return result;
    }

    private string EmitWeakRefNew(BoundWeakRefNew n)
    {
        var target = EmitR(n.Target);
        if (n.Target.Type.IsReferenceType)
        {
            _stmtTemps.Add(target);
        }

        return Call("arc_weakref_new", [new("ptr", target), new("ptr", AllocationSiteOperand(n.Site)), new("ptr", ReflectionWeakTypeInfo(n.Type))]);
    }

    private string EmitWeakRefTryGet(BoundWeakRefTryGet n)
    {
        var wr = EmitR(n.WeakRef);
        _stmtTemps.Add(wr);
        var got = Call("arc_weakref_try_get", [new("ptr", wr)]);
        StoreRefLValue(n.OutTarget, got);
        return Compare(LLVMIntPredicate.LLVMIntNE, "ptr", got, "null");
    }

    private string EmitGc(BoundGcCall c)
    {
        // Collect and WaitForPendingFinalizers have nothing to do under ARC.
        if (c.Which != GcKind.SuppressFinalize)
        {
            return "";
        }

        var target = EmitR(c.Argument!);
        _stmtTemps.Add(target);
        Call("arc_suppress_finalize", [new("ptr", target)]);
        return "";
    }

    private string EmitWeakRefSet(BoundWeakRefSet n)
    {
        var wr = EmitR(n.WeakRef);
        _stmtTemps.Add(wr);
        var target = EmitR(n.Target);
        if (n.Target.Type.IsReferenceType)
        {
            _stmtTemps.Add(target);
        }

        Call("arc_weakref_set", [new("ptr", wr), new("ptr", target)]);
        return "";
    }

    private void StoreRefLValue(BoundExpr lval, string value)
    {
        var inFlight = _stmtTemps.Count;
        _stmtTemps.Add(value);
        var pins = BeginPins();
        var address = EmitManagedAddress(lval, pins);
        UntrackInFlight(inFlight);
        Call("arc_assign_take_container", [new("ptr", pins.Count == 0 ? "null" : pins[0]), new("ptr", address), new("ptr", value)]);
        EndPins(pins);
    }

    // The runtime takes a C int. Passing the i1 itself leaves the rest of the
    // argument register undefined, so a false value can arrive non-zero and
    // print as True.
    private string ZeroExtendBool(string value) => Cast(LLVMOpcode.LLVMZExt, "i1", value, "i32");

    private string EmitConsole(BoundConsoleCall c)
    {
        var nl = c.Which == ConsoleKind.WriteLine ? 1 : 0;
        if (c.StandardError)
        {
            var value = c.Argument == null ? "null" : EmitR(c.Argument);
            if (c.Argument != null)
            {
                TrackReferenceTemp(c.Argument, value);
            }
            Call("arc_console_error_write", [new("ptr", value), new("i32", nl)]);
            return "";
        }

        if (c.Argument == null)
        {
            Call("arc_console_newline", []);
            return "";
        }

        var t = c.Argument.Type;
        if (t.Kind is TypeKind.String or TypeKind.Struct)
        {
            var v = EmitR(c.Argument);
            if (t.Kind == TypeKind.Struct)
            {
                v = EmitLiteral(new BoundLiteral
                {
                    Type = t,
                    LitKind = Syntax.LiteralKind.String,
                    StringValue = t.Name
                });
            }

            _stmtTemps.Add(v);
            Call("arc_console_write", [new("ptr", v), new("i32", nl)]);
            return "";
        }

        if (t.LlvmType == "i1")
        {
            var v = EmitR(c.Argument);
            Call("arc_console_write_bool", [new("i32", ZeroExtendBool(v)), new("i32", nl)]);
            return "";
        }

        if (t.Name == "char")
        {
            var v = EmitR(c.Argument);
            Call("arc_console_write_char", [new("i32", v), new("i32", nl)]);
            return "";
        }

        if (t.LlvmType == "i64")
        {
            var v = EmitR(c.Argument);
            var write = t.IsUnsignedInteger ? "arc_console_write_uint" : "arc_console_write_int";
            Call(write, [new("i64", v), new("i32", nl)]);
            return "";
        }

        if (t.LlvmType == "i32")
        {
            var v = EmitR(c.Argument);
            var x = Cast(t.IsUnsignedInteger ? LLVMOpcode.LLVMZExt : LLVMOpcode.LLVMSExt, "i32", v, "i64");
            Call("arc_console_write_int", [new("i64", x), new("i32", nl)]);
            return "";
        }

        if (t.LlvmType is "i8" or "i16")
        {
            var v = EmitR(c.Argument);
            var x = Cast(t.IsUnsignedInteger ? LLVMOpcode.LLVMZExt : LLVMOpcode.LLVMSExt, t.LlvmType, v, "i64");
            Call("arc_console_write_int", [new("i64", x), new("i32", nl)]);
            return "";
        }

        if (t.LlvmType == "float")
        {
            var v = EmitR(c.Argument);
            Call("arc_console_write_float", [new("float", v), new("i32", nl)]);
            return "";
        }

        if (t.LlvmType == "double")
        {
            var v = EmitR(c.Argument);
            Call("arc_console_write_double", [new("double", v), new("i32", nl)]);
            return "";
        }

        var rv = EmitR(c.Argument);
        if (t.IsReferenceType)
        {
            _stmtTemps.Add(rv);
        }

        Call("arc_console_write", [new("ptr", rv), new("i32", nl)]);
        return "";
    }
}
