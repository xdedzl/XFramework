namespace XFramework.Entity
{
    public sealed class CommonLogicEntity : LogicEntity
    {
        public override void OnAllocate()
        {
            View.GameObject.SetActive(true);
        }

        public override void OnRecycle()
        {
            View.GameObject.SetActive(false);
        }
    }
}
