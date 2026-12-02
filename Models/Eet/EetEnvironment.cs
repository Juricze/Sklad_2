namespace Sklad_2.Models.Eet
{
    /// <summary>
    /// Cílové prostředí společného technického zařízení FS.
    /// </summary>
    public enum EetEnvironment
    {
        /// <summary>Neprodukční playground — POK končí na -ff, evidence neplatí.</summary>
        Playground = 0,

        /// <summary>Ostrá produkce — až s produkčním certifikátem z DIS+.</summary>
        Production = 1
    }
}
