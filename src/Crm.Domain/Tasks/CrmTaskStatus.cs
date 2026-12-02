namespace Crm.Domain;

// No se llama TaskStatus para no chocar con System.Threading.Tasks.TaskStatus,
// que está en los usings implícitos de todos los proyectos.
public enum CrmTaskStatus
{
    Open,
    Done
}
