using System.Linq.Expressions;

namespace Crm.Domain;

// Devuelve una Expression y no un Func: EF Core solo puede traducir a SQL un árbol de expresión.
// Con un Func la condición se evaluaría en memoria, después de traer todas las filas.
public abstract class Specification<T>
{
    public static Specification<T> All { get; } = new AllSpecification();

    public abstract Expression<Func<T, bool>> ToExpression();

    public bool IsSatisfiedBy(T candidate) => ToExpression().Compile()(candidate);

    public Specification<T> And(Specification<T> other) =>
        this is AllSpecification ? other
        : other is AllSpecification ? this
        : new AndSpecification(this, other);

    private sealed class AllSpecification : Specification<T>
    {
        public override Expression<Func<T, bool>> ToExpression() => _ => true;
    }

    private sealed class AndSpecification(Specification<T> left, Specification<T> right) : Specification<T>
    {
        public override Expression<Func<T, bool>> ToExpression()
        {
            var leftExpression = left.ToExpression();
            var rightExpression = right.ToExpression();
            // Las dos expresiones tienen su propio parámetro "c". Se reescribe el de la derecha
            // con el de la izquierda en vez de usar Expression.Invoke, que EF no siempre traduce.
            var rightBody = new ReplaceParameter(rightExpression.Parameters[0], leftExpression.Parameters[0])
                .Visit(rightExpression.Body);
            return Expression.Lambda<Func<T, bool>>(
                Expression.AndAlso(leftExpression.Body, rightBody), leftExpression.Parameters);
        }
    }

    private sealed class ReplaceParameter(ParameterExpression from, ParameterExpression to) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : node;
    }
}
