using System.Diagnostics;

namespace GamingTweaker.Core
{
    /// <summary>
    /// Garde-fou des appels bloquants (attente d'un processus ou d'une tâche) : ils ne doivent jamais tourner sur le thread de l'interface,
    /// qui resterait figé pendant l'attente. En Debug, une assertion échoue ; dans tous les cas, l'appel est écrit dans app.log.
    /// </summary>
    internal static class ThreadInterface
    {
        /// <summary>Vrai sur le thread du Dispatcher de l'application WPF (faux sans application : routine, tests).</summary>
        public static bool EstActuel()
        {
            var app = System.Windows.Application.Current;
            return app != null && app.Dispatcher.CheckAccess();
        }

        public static void InterdireAttente(string operation)
        {
            if (!EstActuel()) return;
            TraceAppli.Ecrire("Appel bloquant sur le thread de l'interface : " + operation);
            Debug.Assert(false, "Appel bloquant sur le thread de l'interface : " + operation);
        }
    }
}
