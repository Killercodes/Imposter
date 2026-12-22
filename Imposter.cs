using System.Collections.Concurrent;
using System.Linq.Expressions;
using System.Reflection;
using System.Reflection.Emit;

namespace MockingBird
{
    public class ImposterHandler<T> where T : class
    {
        internal readonly Dictionary<MethodInfo, Delegate> Overrides = new();
        internal readonly T? Target;
        internal readonly bool CallBase;

        public List<(MethodInfo Method, object?[]? Args)> Invocations { get; } = new();

        internal ImposterHandler(T? target, bool callBase = false)
        {
            Target = target;
            CallBase = callBase;
        }

        // 1. General Delegate Fallbacks
        public void SetupReturn(Expression<Action<T>> expr, Delegate behavior)
        {
            var method = ExtractAndValidateMethod(expr);
            Overrides[method] = behavior;
        }

        public void SetupReturn<TResult>(Expression<Func<T, TResult>> expr, Delegate behavior)
        {
            var method = ExtractAndValidateMethod(expr);
            Overrides[method] = behavior;
        }

        // 2. Parameterless Methods
        public void SetupReturn(Expression<Action<T>> expr, Action behavior)
        {
            var method = ExtractAndValidateMethod(expr);
            Overrides[method] = behavior;
        }

        public void SetupReturn<TResult>(Expression<Func<T, TResult>> expr, Func<TResult> behavior)
        {
            var method = ExtractAndValidateMethod(expr);
            Overrides[method] = behavior;
        }

        public void SetupReturn<TResult>(Expression<Func<T, TResult>> expr, TResult returnValue)
        {
            var method = ExtractAndValidateMethod(expr);
            Overrides[method] = new Func<TResult>(() => returnValue);
        }

        // 3. Strongly-Typed Overloads (1 to 3 parameters)
        public void SetupReturn<T1>(Expression<Action<T>> expr, Action<T1> behavior)
        {
            var method = ExtractAndValidateMethod(expr);
            Overrides[method] = behavior;
        }

        public void SetupReturn<T1, T2>(Expression<Action<T>> expr, Action<T1, T2> behavior)
        {
            var method = ExtractAndValidateMethod(expr);
            Overrides[method] = behavior;
        }

        public void SetupReturn<T1, T2, T3>(Expression<Action<T>> expr, Action<T1, T2, T3> behavior)
        {
            var method = ExtractAndValidateMethod(expr);
            Overrides[method] = behavior;
        }

        public void SetupReturn<T1, TResult>(Expression<Func<T, TResult>> expr, Func<T1, TResult> behavior)
        {
            var method = ExtractAndValidateMethod(expr);
            Overrides[method] = behavior;
        }

        public void SetupReturn<T1, T2, TResult>(Expression<Func<T, TResult>> expr, Func<T1, T2, TResult> behavior)
        {
            var method = ExtractAndValidateMethod(expr);
            Overrides[method] = behavior;
        }

        public void SetupReturn<T1, T2, T3, TResult>(Expression<Func<T, TResult>> expr, Func<T1, T2, T3, TResult> behavior)
        {
            var method = ExtractAndValidateMethod(expr);
            Overrides[method] = behavior;
        }

        // 4. Property Getter & Setter Setup
        public void SetupProperty<TProp>(Expression<Func<T, TProp>> propertyExpr, TProp initialValue)
        {
            if (propertyExpr.Body is not MemberExpression memberExpr || memberExpr.Member is not PropertyInfo propInfo)
            {
                throw new ArgumentException("Expression must be a property access (e.g., x => x.MyProperty).");
            }

            TProp currentValue = initialValue;

            if (propInfo.GetMethod != null)
            {
                ValidateMethodOverridable(propInfo.GetMethod);
                Overrides[propInfo.GetMethod] = new Func<TProp>(() => currentValue);
            }

            if (propInfo.SetMethod != null)
            {
                ValidateMethodOverridable(propInfo.SetMethod);
                Overrides[propInfo.SetMethod] = new Action<TProp>(val => currentValue = val);
            }
        }

        // 5. Call Verification Helpers
        public void Verify(Expression<Action<T>> expr, int? expectedTimes = null)
        {
            var method = ExtractAndValidateMethod(expr);
            VerifyInternal(method, expectedTimes);
        }

        public void Verify<TResult>(Expression<Func<T, TResult>> expr, int? expectedTimes = null)
        {
            var method = ExtractAndValidateMethod(expr);
            VerifyInternal(method, expectedTimes);
        }

        private void VerifyInternal(MethodInfo method, int? expectedTimes)
        {
            int actualCount = Invocations.Count(inv => inv.Method == method);

            if (expectedTimes.HasValue && actualCount != expectedTimes.Value)
            {
                throw new Exception($"Verification failed for '{method.Name}': expected {expectedTimes.Value} call(s), but received {actualCount}.");
            }

            if (!expectedTimes.HasValue && actualCount == 0)
            {
                throw new Exception($"Verification failed for '{method.Name}': expected at least 1 call, but received 0.");
            }
        }

        // 6. Legacy String Overload (for backward compatibility with nameof)
        public void SetupReturn<T1, TResult>(string methodName, Func<T1, TResult> behavior)
        {
            var method = typeof(T).GetMethod(methodName)
                ?? throw new MissingMethodException(typeof(T).Name, methodName);
            ValidateMethodOverridable(method);
            Overrides[method] = behavior;
        }

        private static MethodInfo ExtractAndValidateMethod(LambdaExpression expr)
        {
            if (expr.Body is not MethodCallExpression call)
            {
                throw new ArgumentException("Expression must be a method call.");
            }

            var method = call.Method;
            ValidateMethodOverridable(method);
            return method;
        }

        private static void ValidateMethodOverridable(MethodInfo method)
        {
            if (method.DeclaringType?.IsInterface == false && (!method.IsVirtual || method.IsFinal))
            {
                throw new NotSupportedException($"Non-overridable member '{method.Name}' cannot be mocked.");
            }
        }

        public object? HandleInvocation(MethodInfo method, object?[]? args, Func<object?[]?, object?>? callBase = null)
        {
            object?[]? argsSnapshot = args != null ? (object?[])args.Clone() : null;
            Invocations.Add((method, argsSnapshot));

            // 1. Custom override (supports parameterless lambdas even when method has args)
            if (Overrides.TryGetValue(method, out var custom))
            {
                if (custom.Method.GetParameters().Length == 0)
                {
                    return custom.DynamicInvoke();
                }

                return custom.DynamicInvoke(args);
            }

            // 2. Wrapped real instance (Interface Spy)
            if (Target != null)
            {
                return method.Invoke(Target, args);
            }

            // 3. Base virtual method (Concrete Class Spy when callBase: true)
            if (CallBase && callBase != null)
            {
                return callBase(args);
            }

            // 4. Smart Async Task / Task<T> / ValueTask / ValueTask<T> Defaults
            var returnType = method.ReturnType;

            if (returnType == typeof(Task))
            {
                return Task.CompletedTask;
            }

            if (returnType.IsGenericType && returnType.GetGenericTypeDefinition() == typeof(Task<>))
            {
                var resultType = returnType.GetGenericArguments()[0];
                var defaultResult = GetDefaultValue(resultType);
                var fromResultMethod = typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(resultType);
                return fromResultMethod.Invoke(null, new[] { defaultResult });
            }

            if (returnType == typeof(ValueTask))
            {
                return default(ValueTask);
            }

            if (returnType.IsGenericType && returnType.GetGenericTypeDefinition() == typeof(ValueTask<>))
            {
                var resultType = returnType.GetGenericArguments()[0];
                var defaultResult = GetDefaultValue(resultType);
                return Activator.CreateInstance(returnType, defaultResult);
            }

            // 5. Pure Mock default return
            return GetDefaultValue(returnType);
        }

        private static object? GetDefaultValue(Type type)
        {
            if (type == typeof(void))
            {
                return null;
            }

            if (type.IsValueType)
            {
                return Activator.CreateInstance(type);
            }

            return null;
        }
    }

    public class InterfaceProxy<T> : DispatchProxy where T : class
    {
        internal ImposterHandler<T> Controller = null!;

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod == null)
            {
                return null;
            }

            return Controller.HandleInvocation(targetMethod, args);
        }
    }

    public static class Imposter
    {
        private static readonly ModuleBuilder ModuleBuilder;
        private static readonly ConcurrentDictionary<Type, Type> ProxyTypeCache = new();

        static Imposter()
        {
            var asmName = new AssemblyName("DynamicMockAssembly");
            var asmBuilder = AssemblyBuilder.DefineDynamicAssembly(asmName, AssemblyBuilderAccess.Run);
            ModuleBuilder = asmBuilder.DefineDynamicModule("MainModule");
        }

        public static (T Instance, ImposterHandler<T> Controller) ForInterface<T>(T? realTarget = null) where T : class
        {
            if (!typeof(T).IsInterface)
            {
                throw new ArgumentException($"{typeof(T).Name} must be an interface. Use ForClass<T> for classes.");
            }

            var controller = new ImposterHandler<T>(realTarget);
            object proxy = DispatchProxy.Create<T, InterfaceProxy<T>>();
            ((InterfaceProxy<T>)proxy).Controller = controller;
            return ((T)proxy, controller);
        }

        public static (T Instance, ImposterHandler<T> Controller) ForClass<T>(bool callBase = false, params object?[] ctorArgs) where T : class
        {
            var baseType = typeof(T);
            if (baseType.IsSealed)
            {
                throw new NotSupportedException($"Cannot mock sealed class {baseType.Name} without a profiler library.");
            }

            var controller = new ImposterHandler<T>(null, callBase);
            var generatedType = ProxyTypeCache.GetOrAdd(baseType, BuildProxyType);

            var matchedCtor = generatedType.GetConstructors()
                .FirstOrDefault(c =>
                {
                    var ps = c.GetParameters();
                    if (ps.Length != ctorArgs.Length + 1)
                    {
                        return false;
                    }

                    for (int i = 0; i < ctorArgs.Length; i++)
                    {
                        if (ctorArgs[i] != null && !ps[i + 1].ParameterType.IsInstanceOfType(ctorArgs[i]))
                        {
                            return false;
                        }
                    }

                    return true;
                }) ?? throw new MissingMethodException($"No matching accessible constructor found on {baseType.Name}.");

            var allArgs = new object?[ctorArgs.Length + 1];
            allArgs[0] = controller;
            Array.Copy(ctorArgs, 0, allArgs, 1, ctorArgs.Length);

            var instance = (T)matchedCtor.Invoke(allArgs);
            return (instance, controller);
        }

        private static Type BuildProxyType(Type baseType)
        {
            var handlerType = typeof(ImposterHandler<>).MakeGenericType(baseType);
            var typeBuilder = ModuleBuilder.DefineType($"{baseType.Name}_Mock_{Guid.NewGuid():N}", TypeAttributes.Public, baseType);
            var ctrlField = typeBuilder.DefineField("_ctrl", handlerType, FieldAttributes.Private);

            var constructors = baseType.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                .Where(c => !c.IsPrivate);

            foreach (var baseCtor in constructors)
            {
                var baseParamTypes = baseCtor.GetParameters().Select(p => p.ParameterType).ToArray();
                var ctorParams = new[] { handlerType }.Concat(baseParamTypes).ToArray();

                var ctorBuilder = typeBuilder.DefineConstructor(MethodAttributes.Public, CallingConventions.Standard, ctorParams);
                var ctorIl = ctorBuilder.GetILGenerator();

                ctorIl.Emit(OpCodes.Ldarg_0);
                for (int i = 0; i < baseParamTypes.Length; i++)
                {
                    ctorIl.Emit(OpCodes.Ldarg, i + 2);
                }
                ctorIl.Emit(OpCodes.Call, baseCtor);

                ctorIl.Emit(OpCodes.Ldarg_0);
                ctorIl.Emit(OpCodes.Ldarg_1);
                ctorIl.Emit(OpCodes.Stfld, ctrlField);
                ctorIl.Emit(OpCodes.Ret);
            }

            var virtualMethods = baseType.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .Where(m => m.IsVirtual && !m.IsFinal && m.DeclaringType != typeof(object));

            var handleInvocationMethod = handlerType.GetMethod(nameof(ImposterHandler<object>.HandleInvocation))!;

            foreach (var method in virtualMethods)
            {
                var parameters = method.GetParameters();
                var paramTypes = parameters.Select(p => p.ParameterType).ToArray();

                // 1. Emit private helper: object __Base_MethodName(object[] args) => base.Method(...)
                var baseHelper = typeBuilder.DefineMethod(
                    $"__Base_{method.Name}_{Guid.NewGuid():N}",
                    MethodAttributes.Private,
                    typeof(object),
                    new[] { typeof(object[]) });

                var baseIl = baseHelper.GetILGenerator();
                baseIl.Emit(OpCodes.Ldarg_0);

                for (int i = 0; i < paramTypes.Length; i++)
                {
                    var pType = paramTypes[i];
                    if (pType.IsByRef)
                    {
                        var elemType = pType.GetElementType()!;
                        var local = baseIl.DeclareLocal(elemType);

                        baseIl.Emit(OpCodes.Ldarg_1);
                        baseIl.Emit(OpCodes.Ldc_I4, i);
                        baseIl.Emit(OpCodes.Ldelem_Ref);
                        if (elemType.IsValueType)
                        {
                            baseIl.Emit(OpCodes.Unbox_Any, elemType);
                        }
                        else
                        {
                            baseIl.Emit(OpCodes.Castclass, elemType);
                        }
                        baseIl.Emit(OpCodes.Stloc, local);
                        baseIl.Emit(OpCodes.Ldloca, local);
                    }
                    else
                    {
                        baseIl.Emit(OpCodes.Ldarg_1);
                        baseIl.Emit(OpCodes.Ldc_I4, i);
                        baseIl.Emit(OpCodes.Ldelem_Ref);
                        if (pType.IsValueType)
                        {
                            baseIl.Emit(OpCodes.Unbox_Any, pType);
                        }
                        else
                        {
                            baseIl.Emit(OpCodes.Castclass, pType);
                        }
                    }
                }

                baseIl.Emit(OpCodes.Call, method);

                if (method.ReturnType == typeof(void))
                {
                    baseIl.Emit(OpCodes.Ldnull);
                }
                else if (method.ReturnType.IsValueType)
                {
                    baseIl.Emit(OpCodes.Box, method.ReturnType);
                }

                baseIl.Emit(OpCodes.Ret);

                // 2. Emit public virtual override
                var mBuilder = typeBuilder.DefineMethod(
                    method.Name,
                    MethodAttributes.Public | MethodAttributes.Virtual,
                    method.ReturnType,
                    paramTypes);

                if (method.IsGenericMethodDefinition)
                {
                    var genericArgs = method.GetGenericArguments();
                    var genericParamBuilders = mBuilder.DefineGenericParameters(genericArgs.Select(g => g.Name).ToArray());
                    for (int i = 0; i < genericArgs.Length; i++)
                    {
                        genericParamBuilders[i].SetGenericParameterAttributes(genericArgs[i].GenericParameterAttributes);
                    }
                }

                var il = mBuilder.GetILGenerator();

                il.Emit(OpCodes.Ldc_I4, paramTypes.Length);
                il.Emit(OpCodes.Newarr, typeof(object));

                for (int i = 0; i < paramTypes.Length; i++)
                {
                    il.Emit(OpCodes.Dup);
                    il.Emit(OpCodes.Ldc_I4, i);
                    il.Emit(OpCodes.Ldarg, i + 1);

                    var pType = paramTypes[i];
                    if (pType.IsByRef)
                    {
                        var elemType = pType.GetElementType()!;
                        il.Emit(OpCodes.Ldobj, elemType);
                        if (elemType.IsValueType)
                        {
                            il.Emit(OpCodes.Box, elemType);
                        }
                    }
                    else if (pType.IsValueType)
                    {
                        il.Emit(OpCodes.Box, pType);
                    }

                    il.Emit(OpCodes.Stelem_Ref);
                }

                var argsLocal = il.DeclareLocal(typeof(object[]));
                il.Emit(OpCodes.Stloc, argsLocal);

                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldftn, baseHelper);
                il.Emit(OpCodes.Newobj, typeof(Func<object?[]?, object?>).GetConstructor(new[] { typeof(object), typeof(IntPtr) })!);
                var baseDelLocal = il.DeclareLocal(typeof(Func<object?[]?, object?>));
                il.Emit(OpCodes.Stloc, baseDelLocal);

                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldfld, ctrlField);
                il.Emit(OpCodes.Ldtoken, method);
                il.Emit(OpCodes.Ldtoken, baseType);
                il.Emit(OpCodes.Call, typeof(MethodBase).GetMethod(
                    nameof(MethodBase.GetMethodFromHandle),
                    new[] { typeof(RuntimeMethodHandle), typeof(RuntimeTypeHandle) })!);
                il.Emit(OpCodes.Castclass, typeof(MethodInfo));
                il.Emit(OpCodes.Ldloc, argsLocal);
                il.Emit(OpCodes.Ldloc, baseDelLocal);
                il.Emit(OpCodes.Callvirt, handleInvocationMethod);

                var retLocal = method.ReturnType != typeof(void) ? il.DeclareLocal(typeof(object)) : null;
                if (retLocal != null)
                {
                    il.Emit(OpCodes.Stloc, retLocal);
                }
                else
                {
                    il.Emit(OpCodes.Pop);
                }

                for (int i = 0; i < paramTypes.Length; i++)
                {
                    if (paramTypes[i].IsByRef)
                    {
                        var elemType = paramTypes[i].GetElementType()!;
                        il.Emit(OpCodes.Ldarg, i + 1);
                        il.Emit(OpCodes.Ldloc, argsLocal);
                        il.Emit(OpCodes.Ldc_I4, i);
                        il.Emit(OpCodes.Ldelem_Ref);

                        if (elemType.IsValueType)
                        {
                            il.Emit(OpCodes.Unbox_Any, elemType);
                        }
                        else
                        {
                            il.Emit(OpCodes.Castclass, elemType);
                        }

                        il.Emit(OpCodes.Stobj, elemType);
                    }
                }

                if (retLocal != null)
                {
                    il.Emit(OpCodes.Ldloc, retLocal);
                    if (method.ReturnType.IsValueType)
                    {
                        il.Emit(OpCodes.Unbox_Any, method.ReturnType);
                    }
                }

                il.Emit(OpCodes.Ret);
            }

            return typeBuilder.CreateType()!;
        }
    }
}
