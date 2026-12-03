using System.Collections;
using UnityEngine;

public abstract class CardEffectData : ScriptableObject
{
    public abstract void Execute(CardResolveContext context);

    public virtual IEnumerator ExecuteRoutine(CardResolveContext context)
    {
        Execute(context);
        yield break;
    }
}