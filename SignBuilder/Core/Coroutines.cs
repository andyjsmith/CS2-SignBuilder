using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace SignBuilder.Core
{
    /// <summary>Coroutines that cannot be lost to an exception.</summary>
    public static class Coroutines
    {
        /// <summary>
        /// Runs <paramref name="routine"/> and the coroutines it yields as one, and passes an exception in any of them to
        /// <paramref name="onError"/>. Left to Unity, an exception in a yielded coroutine ends that one alone: the one
        /// waiting for it never goes on, and never cleans up after itself.
        /// </summary>
        public static IEnumerator Guarded(IEnumerator routine, Action<Exception> onError)
        {
            var stack = new List<IEnumerator>();
            stack.Add(routine);
            while (stack.Count > 0)
            {
                Exception failure = null;
                var more = false;
                object current = null;
                try
                {
                    more = stack[stack.Count - 1].MoveNext();
                    if (more) current = stack[stack.Count - 1].Current;
                }
                catch (Exception e)
                {
                    failure = e;
                }
                if (failure != null)
                {
                    // Innermost first, so their "finally" blocks run.
                    for (var i = stack.Count - 1; i >= 0; i--) (stack[i] as IDisposable)?.Dispose();
                    onError(failure);
                    yield break;
                }
                if (!more) stack.RemoveAt(stack.Count - 1);
                // Unity's own waits (WaitForSecondsRealtime) are enumerators too.
                else if (current is IEnumerator inner && !(current is CustomYieldInstruction)) stack.Add(inner);
                else yield return current;
            }
        }
    }
}
