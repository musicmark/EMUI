// SPDX-License-Identifier: LGPL-3.0-or-later
// source-embedded 모드의 Host 합류 (ARCHITECTURE.md §2.2-3).
// 모드는 EMUI.Bridge.1.dll을 컴파일 시점에 참조하지 않습니다. 전역 이름공간의 EMUI.Bridge.*는 모드 안에 함께 컴파일된 사본이고,
// 실제 Bridge는 실행 중에 이름으로 찾아 리플렉션으로만 씁니다. Bridge 인터페이스를 구현하는 어댑터는 Bridge가 있을 때만
// Reflection.Emit으로 만들어 냅니다. 그래서 Bridge가 없어도 모드의 어떤 형식도 로드에 실패하지 않습니다
// (정적 어댑터를 두면 다른 모드가 Assembly.GetTypes()로 형식을 훑을 때 ReflectionTypeLoadException이 납니다).
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;

namespace EMUI.Embedded {
    internal static class BridgeJoin {
        private const string BridgeAssembly = "EMUI.Bridge.1";
        private static Assembly? _bridge;
        private static bool _looked;

        private static Assembly? Bridge {
            get {
                if (_looked) return _bridge;
                _looked = true;
                _bridge = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == BridgeAssembly);
                if (_bridge == null) {
                    try { _bridge = Assembly.Load(BridgeAssembly); } // MelonLoader가 UserLibs에서 찾아 줌
                    catch { _bridge = null; }
                }
                return _bridge;
            }
        }

        private static Type? T(string name) => Bridge?.GetType("EMUI.Bridge." + name, false);

        /// <summary>Bridge가 있으면 Host 레지스트리에 창을 등록합니다 (Host가 나중에 붙어도 전달됨). 없거나 실패하면 false.</summary>
        public static bool TryRegister(EMUI.Bridge.IEmuiGeneratedWindow w) {
            try {
                var iface = T("IEmuiGeneratedWindow");
                var ext = T("EmuiRegistryExtensions");
                if (iface == null || ext == null) return false;
                var adapter = AdapterFactory.Create(iface, w, MakeDescriptor(w.Descriptor));
                ext.GetMethod("RegisterWindow")!.Invoke(null, new object?[] { adapter, null });
                return true;
            } catch (Exception e) {
                EmuiEmbedded.Log(w.Descriptor.ModId, "EMUI Bridge 등록 실패, 단독 실행으로 전환: " + (e.InnerException ?? e).Message);
                return false;
            }
        }

        public static bool HostAttached() {
            try { return T("EmuiRegistry")?.GetProperty("IsHostAttached")?.GetValue(null) is bool b && b; }
            catch { return false; }
        }

        public static void Unregister(string modId) {
            try { T("EmuiRegistry")?.GetMethod("Unregister")?.Invoke(null, new object[] { modId }); }
            catch { /* Bridge 없음 */ }
        }

        private static object MakeDescriptor(EMUI.Bridge.EmuiModDescriptor d) {
            var descType = T("EmuiModDescriptor")!;
            var hintsType = T("EmuiWindowHints")!;
            var desc = Activator.CreateInstance(descType, d.ModId, d.DisplayName)!;
            void Set(object o, string p, object v) => o.GetType().GetProperty(p)!.SetValue(o, v);
            Set(desc, "RequiredContract", d.RequiredContract);
            Set(desc, "Width", d.Width);
            Set(desc, "Height", d.Height);
            Set(desc, "Features", d.Features);
            var hints = Activator.CreateInstance(hintsType)!;
            Set(hints, "LazyMount", d.Hints.LazyMount);
            Set(hints, "UnmountOnClose", d.Hints.UnmountOnClose);
            Set(hints, "ObjectPool", d.Hints.ObjectPool);
            Set(hints, "SubCanvasPerWindow", d.Hints.SubCanvasPerWindow);
            Set(desc, "Hints", hints);
            return desc;
        }
    }

    /// <summary>
    /// 실제 Bridge의 IEmuiGeneratedWindow를 구현하는 어댑터 형식을 실행 중에 만듭니다.
    /// 메서드는 모드 안의 사본 인터페이스로 그대로 넘기고, Descriptor는 미리 만든 실제 디스크립터를, DynamicBind는
    /// <see cref="EmuiEmbeddedInterop.ForwardDynamicBind"/>를 거칩니다 (툴팁 콜백을 실제 컨텍스트로 옮김).
    /// </summary>
    internal static class AdapterFactory {
        private static readonly Dictionary<(Type, bool), Type> Cache = new Dictionary<(Type, bool), Type>();

        public static object Create(Type realIface, EMUI.Bridge.IEmuiGeneratedWindow w, object realDescriptor) {
            // binary_layout 창: Host Bridge에 IEmuiBinaryWindow(계약 1.2+)가 있으면 그것도 구현해 .emuib를 넘깁니다.
            var realBin = w is EMUI.Bridge.IEmuiBinaryWindow ? realIface.Assembly.GetType("EMUI.Bridge.IEmuiBinaryWindow") : null;
            var key = (realIface, realBin != null);
            if (!Cache.TryGetValue(key, out var type)) Cache[key] = type = Build(realIface, realDescriptor.GetType(), realBin);
            return Activator.CreateInstance(type, w, realDescriptor)!;
        }

        private static Type Build(Type realIface, Type realDescType, Type? realBin) {
            var copyIface = typeof(EMUI.Bridge.IEmuiGeneratedWindow);
            var asmName = new AssemblyName("EMUI.Embedded.BridgeAdapter." + Guid.NewGuid().ToString("N"));
            var ab = AssemblyBuilder.DefineDynamicAssembly(asmName, AssemblyBuilderAccess.Run);
            var mb = ab.DefineDynamicModule(asmName.Name!);
            var ifaces = realBin != null ? new[] { realIface, realBin } : new[] { realIface };
            var tb = mb.DefineType("BridgeWindowAdapter", TypeAttributes.Public | TypeAttributes.Sealed | TypeAttributes.Class, typeof(object), ifaces);
            var fW = tb.DefineField("_w", copyIface, FieldAttributes.Private | FieldAttributes.InitOnly);
            var fD = tb.DefineField("_d", realDescType, FieldAttributes.Private | FieldAttributes.InitOnly);

            var ctor = tb.DefineConstructor(MethodAttributes.Public, CallingConventions.Standard, new[] { copyIface, realDescType });
            var il = ctor.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Call, typeof(object).GetConstructor(Type.EmptyTypes)!);
            il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldarg_1); il.Emit(OpCodes.Stfld, fW);
            il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldarg_2); il.Emit(OpCodes.Stfld, fD);
            il.Emit(OpCodes.Ret);

            var forwardBind = typeof(EmuiEmbeddedInterop).GetMethod(nameof(EmuiEmbeddedInterop.ForwardDynamicBind))!;
            foreach (var im in realIface.GetMethods()) {
                var ps = im.GetParameters().Select(p => p.ParameterType).ToArray();
                var m = tb.DefineMethod(im.Name, MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.Final | MethodAttributes.HideBySig | MethodAttributes.NewSlot,
                    im.ReturnType, ps);
                var g = m.GetILGenerator();
                if (im.Name == "get_Descriptor") {
                    g.Emit(OpCodes.Ldarg_0); g.Emit(OpCodes.Ldfld, fD);
                } else if (im.Name == "DynamicBind") {
                    g.Emit(OpCodes.Ldarg_1); g.Emit(OpCodes.Ldarg_0); g.Emit(OpCodes.Ldfld, fW);
                    g.Emit(OpCodes.Call, forwardBind);
                } else {
                    var target = copyIface.GetMethod(im.Name, ps)
                                 ?? throw new MissingMethodException(copyIface.FullName, im.Name); // 사본보다 새 계약 → 합류하지 않음
                    g.Emit(OpCodes.Ldarg_0); g.Emit(OpCodes.Ldfld, fW);
                    for (short i = 1; i <= ps.Length; i++) g.Emit(OpCodes.Ldarg, i);
                    g.Emit(OpCodes.Callvirt, target);
                }
                g.Emit(OpCodes.Ret);
                tb.DefineMethodOverride(m, im);
            }
            if (realBin != null) {
                var getter = realBin.GetProperty("Binary")!.GetGetMethod()!;
                var m = tb.DefineMethod("EMUI.Bridge.IEmuiBinaryWindow.get_Binary", MethodAttributes.Private | MethodAttributes.Virtual | MethodAttributes.Final | MethodAttributes.HideBySig | MethodAttributes.NewSlot | MethodAttributes.SpecialName,
                    typeof(byte[]), Type.EmptyTypes);
                var g = m.GetILGenerator();
                var copyBin = typeof(EMUI.Bridge.IEmuiBinaryWindow);
                g.Emit(OpCodes.Ldarg_0); g.Emit(OpCodes.Ldfld, fW);
                g.Emit(OpCodes.Castclass, copyBin);
                g.Emit(OpCodes.Callvirt, copyBin.GetProperty("Binary")!.GetGetMethod()!);
                g.Emit(OpCodes.Ret);
                tb.DefineMethodOverride(m, getter);
            }
            return tb.CreateTypeInfo()!.AsType();
        }
    }

    /// <summary>실행 중 만든 어댑터가 부르는 공개 진입점 (직접 쓰지 마세요).</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    public static class EmuiEmbeddedInterop {
        /// <summary>DynamicBind의 툴팁을 훑는 슬롯 범위 (.emui 노드 수보다 충분히 큼).</summary>
        private const int MaxSlots = 1024;

        /// <summary>모드 쪽 DynamicBind를 실행하고, 등록된 툴팁 콜백을 실제 Bridge의 EmuiBindContext로 옮깁니다.</summary>
        public static void ForwardDynamicBind(object realContext, EMUI.Bridge.IEmuiGeneratedWindow w) {
            var mine = new EMUI.Bridge.EmuiBindContext();
            w.DynamicBind(mine);
            var set = realContext.GetType().GetMethod("SetTooltip");
            if (set == null) return;
            for (int slot = 0; slot < MaxSlots; slot++)
                if (mine.TryGetTooltip(slot, out var f) && f != null) set.Invoke(realContext, new object[] { slot, f });
        }
    }
}
