namespace HomeTools.SDAT
{
    internal abstract class HashGenerator
    {

        public virtual void SetHashLen(int len)
        {
        }

        public virtual void DoInit(byte[] key)
        {
        }

        public virtual void DoUpdate(byte[] i, int inOffset, int len)
        {
        }

        public virtual bool DoFinal(byte[] generateHash) => false;
    }
}