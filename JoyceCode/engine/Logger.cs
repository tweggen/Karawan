using System;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

/*
 * plent-o-matic: your job is our business
 *
 * 
 * 
 */
namespace engine
{
    static public class Logger
    {
        private static object _lo = new();

        private static ILogTarget _logTarget = null;


        public enum Level
        {
            Fatal = 0,
            Error = 100,
            Warning = 200,
            Wonder = 300,
            Trace = 400,
            Detail = 500,
            All = 1000
        }
        

        private static string _createLogEntry(in Level level, in string msg)
        {
            string strLevel;
            var now = DateTime.UtcNow;

            if( level == Level.Fatal )
            {
                strLevel = "Fatal";
            } else if( level == Level.Error )
            {
                strLevel = "Error";
            } else if( level == Level.Warning )
            {
                strLevel = "Warning";
            } else if( level == Level.Wonder) 
            {
                strLevel = "Wonder";
            } else if( level == Level.Trace ) 
            {
                strLevel = "Trace";
            } else if( level == Level.Detail )
            {
                strLevel = "Detail";
            } else
            {
                strLevel = $"{(int)level}";
            }

            StackFrame stackFrame = new StackFrame(2, true);
            var fileName = stackFrame.GetFileName();
            if (null == fileName) fileName = "";
            var lineNumber = stackFrame.GetFileLineNumber();
            string type = "(null type name)";
            string methodName = "(null method name)";
            var method = stackFrame.GetMethod();
            if (method != null)
            {
                var reflectedType = method.ReflectedType;
                if (reflectedType != null)
                {
                    if (reflectedType.Name != null)
                    {
                        type = reflectedType.Name;
                    }
                }

                if (method.Name != null)
                {
                    methodName = method.Name;
                }
            }

            return $"{now}{now.Millisecond:D3}{now.Microsecond:D3} {fileName}:{lineNumber}: {type}:{methodName}: {strLevel}: {msg}";
        }
        

        public static void Log(in Level level, in string logEntry)
        {
            ILogTarget logTarget = null;
            lock (_lo) {
                logTarget = _logTarget;
            }
            if (null != logTarget)
            {
                logTarget.AddLogEntry(level, logEntry);
            }
            else
            {
                Console.Error.WriteLine(logEntry);
            }
        }
        

        public static void Trace(in string msg)
        {
            Log(Level.Trace, _createLogEntry(Level.Trace, msg));
        }

        /// <summary>
        /// Filtered Trace: string is NEVER built when the category is disabled.
        /// Usage: Trace(Dc.Pathfinding, $"...{expr}...");
        ///
        /// Calls _createLogEntry/Log directly (not via Trace(string)) so the
        /// stack depth matches _createLogEntry's skip-2 contract — otherwise
        /// the file/line/type/method in every filtered log entry resolves to
        /// this wrapper instead of the real caller.
        /// </summary>
        public static void Trace(engine.Dc category,
            [InterpolatedStringHandlerArgument("category")]
            ref engine.DebugInterpolatedStringHandler message)
        {
            if (message.IsEnabled)
                Log(Level.Trace, _createLogEntry(Level.Trace, message.ToStringAndClear()));
        }

        public static void Wonder(in string msg)
        {

            Log(Level.Wonder, _createLogEntry(Level.Wonder, msg));
        }

        public static void Wonder(engine.Dc category,
            [InterpolatedStringHandlerArgument("category")]
            ref engine.DebugInterpolatedStringHandler message)
        {
            if (message.IsEnabled)
                Log(Level.Wonder, _createLogEntry(Level.Wonder, message.ToStringAndClear()));
        }

        public static void Warning(in string msg)
        {
            Log(Level.Warning, _createLogEntry(Level.Warning, msg));
        }

        /*
         * There is deliberately NO Warning(Dc, ref DebugInterpolatedStringHandler).
         *
         * There used to be, and it silenced 57 call sites. An interpolated string argument
         * prefers the handler overload, so every `Warning(_dc, $"...")` in the tree bound
         * to it and then emitted nothing unless that debug CATEGORY happened to be enabled
         * - while the overload immediately below it documents itself as "Always emits (not
         * filtered)". Two overloads, opposite behaviour, and the silent one wins overload
         * resolution.
         *
         * It cost real time. TaleSpawnOperator has carried a post-spawn health check saying
         * "E-to-Talk will not work" for exactly the symptom being chased, and it never
         * printed. Two rounds of investigation went by with "no logs" taken as evidence
         * that nothing was wrong.
         *
         * A category filter decides how much TRACE detail to keep. A warning is not detail;
         * it is the program saying something is wrong, and no display setting should be
         * able to swallow it. Removing the overload sends every existing call to the
         * always-emitting one - the string is now built eagerly, which is the correct
         * trade for something that should be rare.
         */

        public static void Error(in string msg)
        {
            Log(Level.Error, _createLogEntry(Level.Error, msg));
        }

        /// <summary>
        /// Warning with category prefix. Always emits (not filtered).
        /// Useful for subsystem-specific warning categorization in logs.
        /// </summary>
        public static void Warning(engine.Dc category, in string message)
        {
            Warning($"[{category}] {message}");
        }

        /// <summary>
        /// Error with category prefix. Always emits (not filtered).
        /// Useful for subsystem-specific error categorization in logs.
        /// </summary>
        public static void Error(engine.Dc category, in string message)
        {
            Error($"[{category}] {message}");
        }

        /// <summary>Forwarding accessor so Is(Dc.X) works without extra using directive.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool Is(engine.Dc category) => engine.DebugFilter.Is(category);

        [DoesNotReturn]
        public static void ErrorThrow(in string msg, Func<string, SystemException> excFunc )
        {
            var logEntry = _createLogEntry(Level.Error, msg);
            Log(Level.Error, logEntry);
            throw excFunc(logEntry);
        }
        

        [DoesNotReturn]
        public static void ErrorThrow<E>(in string msg) where E : new()
        {
            var logEntry = _createLogEntry(Level.Error, msg);
            Log(Level.Error, logEntry);
            throw (System.Exception) Activator.CreateInstance(typeof(E),msg);
        }
        

        public static void Fatal(in string module, in string msg)
        {
            var logEntry = _createLogEntry(Level.Error, (msg!=null)?msg:"[no message provided]");
            Log(Level.Fatal, msg);
            throw new InvalidOperationException(logEntry);
        }
        

        /**
         * Write out whatever the log target still buffers (KAR-551): the console logger drains on a
         * low-priority thread, 30 lines per 100 ms, and a process that exits drops the rest - a
         * headless test run lost its last minute of log, the part that says why it failed.
         */
        public static void Flush()
        {
            ILogTarget logTarget;
            lock (_lo) { logTarget = _logTarget; }
            (logTarget as ConsoleLogger)?.Flush();
        }


        public static void SetLogTarget( ILogTarget logTarget )
        {
            lock(_lo)
            {
                _logTarget = logTarget;
            }
        }

        public static void CatchAll(Action action)
        {
            try
            {
                action();
            }
            catch (Exception e)
            {
                Error($"Caught exception {e}");
            }
        }
    }
}
