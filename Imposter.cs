using ConsoleApp2;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Reflection.Emit;

namespace TestProject1
{
    public class ImposterHandler<T> where T : class
    {
        // Key by MethodInfo instead of string so overloads never collide
        internal readonly Dictionary<MethodInfo, Delegate> Overrides = new();
        internal readonly T? Target;
        public List<(MethodInfo Method, object?[]? Args)> Invocations { get; } = new();

        internal ImposterHandler(T? target) => Target = target;

        //Strongly-typed Expression setup for void methods
        public void SetupReturn(Expression<Action<T>> expr, Delegate behavior)
        {
            var method = ExtractAndValidateMethod(expr);
            Overrides[method] = behavior;
        }

        // Strongly-typed Expression setup for methods with return values
        public void SetupReturn<TResult>(Expression<Func<T, TResult>> expr, Delegate behavior)
        {
            var method = ExtractAndValidateMethod(expr);
            Overrides[method] = behavior;
        }

        //With method name
        public void SetupReturn<T1, TResult>(string methodName, Func<T1, TResult> behavior)
        {
            var method = typeof(T).GetMethod(methodName)
                ?? throw new MissingMethodException(typeof(T).Name, methodName);
            Overrides[method] = behavior;
        }

        //Parameterless method with a dynamic return lambda: () => value
        public void SetupReturn<TResult>(Expression<Func<T, TResult>> expr, Func<TResult> behavior)
        {
            var method = ExtractAndValidateMethod(expr);
            Overrides[method] = behavior;
        }

        //Parameterless method with a direct static value: true / "ABC"
        public void SetupReturn<TResult>(Expression<Func<T, TResult>> expr, TResult returnValue)
        {
            var method = ExtractAndValidateMethod(expr);
            Overrides[method] = new Func<TResult>(() => returnValue);
        }

        //Parameterless void method: () => { ... }
        public void SetupReturn(Expression<Action<T>> expr, Action behavior)
        {
            var method = ExtractAndValidateMethod(expr);
            Overrides[method] = behavior;
        }




        private static MethodInfo ExtractAndValidateMethod(LambdaExpression expr)
        {
            if (expr.Body is not MethodCallExpression call)
                throw new ArgumentException("Expression must be a method call.");

            var method = call.Method;

            // Also prevents silent bugs if someone tries to set up a non-virtual concrete method
            if (method.DeclaringType?.IsInterface == false && (!method.IsVirtual || method.IsFinal))
                throw new NotSupportedException($"Non-overridable method '{method.Name}' cannot be mocked.");

            return method;
        }

        public object? HandleInvocation(MethodInfo method, object?[]? args, Func<object?[]?, object?>? callBase = null)
        {
            Invocations.Add((method, args));

            // Lookup by exact MethodInfo signature
            if (Overrides.TryGetValue(method, out var custom))
                return custom.DynamicInvoke(args);

            // Call wrapped real instance (Interface Spy)
            if (Target != null)
                return method.Invoke(Target, args);

            // Call base virtual method (Concrete Class Spy)
            if (callBase != null)
                return callBase(args);

            // Pure Mock default return
            return method.ReturnType.IsValueType && method.ReturnType != typeof(void)
                ? Activator.CreateInstance(method.ReturnType)
                : null;
        }
    }

    public class InterfaceProxy<T> : DispatchProxy where T : class
    {
        internal ImposterHandler<T> Controller = null!;

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            => targetMethod == null ? null : Controller.HandleInvocation(targetMethod, args);
    }

    public static class Imposter
    {
        private static readonly ModuleBuilder ModuleBuilder;

        static Imposter()
        {
            var asmName = new AssemblyName("DynamicMockAssembly");
            var asmBuilder = AssemblyBuilder.DefineDynamicAssembly(asmName, AssemblyBuilderAccess.Run);
            ModuleBuilder = asmBuilder.DefineDynamicModule("MainModule");
        }

        // Create a Mock or Spy for an Interface
        public static (T Instance, ImposterHandler<T> Controller) ForInterface<T>(T? realTarget = null) where T : class
        {
            if (!typeof(T).IsInterface)
                throw new ArgumentException($"{typeof(T).Name} must be an interface. Use ForClass<T> for classes.");

            var controller = new ImposterHandler<T>(realTarget);
            object proxy = DispatchProxy.Create<T, InterfaceProxy<T>>();
            ((InterfaceProxy<T>)proxy).Controller = controller;
            return ((T)proxy, controller);
        }

        // Create a Mock or Spy for a Concrete Class (intercepts virtual methods)
        public static (T Instance, ImposterHandler<T> Controller) ForClass<T>(bool callBase = false, params object?[] ctorArgs) where T : class
        {
            var baseType = typeof(T);
            if (baseType.IsSealed)
                throw new NotSupportedException($"Cannot mock sealed class {baseType.Name} without a profiler library.");

            var controller = new ImposterHandler<T>(null);
            var typeBuilder = ModuleBuilder.DefineType($"{baseType.Name}_Mock_{Guid.NewGuid():N}", TypeAttributes.Public, baseType);

            // Field to hold ImposterHandler<T>
            var ctrlField = typeBuilder.DefineField("_ctrl", typeof(ImposterHandler<T>), FieldAttributes.Private);

            // Constructor forwarding arguments to base class + storing controller
            var baseCtor = baseType.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                .First(c => c.GetParameters().Length == ctorArgs.Length);

            var baseParamTypes = baseCtor.GetParameters().Select(p => p.ParameterType).ToArray();
            var ctorParams = new[] { typeof(ImposterHandler<T>) }.Concat(baseParamTypes).ToArray();

            var ctorBuilder = typeBuilder.DefineConstructor(MethodAttributes.Public, CallingConventions.Standard, ctorParams);
            var ctorIl = ctorBuilder.GetILGenerator();

            // Call base(...)
            ctorIl.Emit(OpCodes.Ldarg_0);
            for (int i = 0; i < baseParamTypes.Length; i++)
                ctorIl.Emit(OpCodes.Ldarg, i + 2);
            ctorIl.Emit(OpCodes.Call, baseCtor);

            // this._ctrl = arg1
            ctorIl.Emit(OpCodes.Ldarg_0);
            ctorIl.Emit(OpCodes.Ldarg_1);
            ctorIl.Emit(OpCodes.Stfld, ctrlField);
            ctorIl.Emit(OpCodes.Ret);

            // Override all virtual methods
            foreach (var method in baseType.GetMethods(BindingFlags.Public | BindingFlags.Instance).Where(m => m.IsVirtual && !m.IsFinal))
            {
                var paramTypes = method.GetParameters().Select(p => p.ParameterType).ToArray();
                var mBuilder = typeBuilder.DefineMethod(method.Name, MethodAttributes.Public | MethodAttributes.Virtual, method.ReturnType, paramTypes);
                var il = mBuilder.GetILGenerator();

                // Pack arguments into object[]
                il.Emit(OpCodes.Ldc_I4, paramTypes.Length);
                il.Emit(OpCodes.Newarr, typeof(object));
                for (int i = 0; i < paramTypes.Length; i++)
                {
                    il.Emit(OpCodes.Dup);
                    il.Emit(OpCodes.Ldc_I4, i);
                    il.Emit(OpCodes.Ldarg, i + 1);
                    if (paramTypes[i].IsValueType) il.Emit(OpCodes.Box, paramTypes[i]);
                    il.Emit(OpCodes.Stelem_Ref);
                }
                var argsLocal = il.DeclareLocal(typeof(object[]));
                il.Emit(OpCodes.Stloc, argsLocal);

                // Call _ctrl.HandleInvocation(MethodInfo, args, null)
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldfld, ctrlField);
                il.Emit(OpCodes.Ldtoken, method);
                il.Emit(OpCodes.Call, typeof(MethodBase).GetMethod(nameof(MethodBase.GetMethodFromHandle), new[] { typeof(RuntimeMethodHandle) })!);
                il.Emit(OpCodes.Castclass, typeof(MethodInfo));
                il.Emit(OpCodes.Ldloc, argsLocal);
                il.Emit(OpCodes.Ldnull);
                il.Emit(OpCodes.Callvirt, typeof(ImposterHandler<T>).GetMethod(nameof(ImposterHandler<T>.HandleInvocation))!);

                if (method.ReturnType == typeof(void))
                    il.Emit(OpCodes.Pop);
                else if (method.ReturnType.IsValueType)
                    il.Emit(OpCodes.Unbox_Any, method.ReturnType);

                il.Emit(OpCodes.Ret);
            }

            var generatedType = typeBuilder.CreateType()!;
            var allArgs = new object?[ctorArgs.Length + 1];
            allArgs[0] = controller;
            Array.Copy(ctorArgs, 0, allArgs, 1, ctorArgs.Length);

            var instance = (T)Activator.CreateInstance(generatedType, allArgs)!;
            return (instance, controller);
        }
    }

}
