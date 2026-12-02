using UnityEngine;
using DG.Tweening;

namespace MatchDefense.Defense.Units
{
    public class Pretzel : Unit
    {
        [Header("<color=yellow>Pretzel</color>")]
        [SerializeField] private GameObject bulletPrefab;
        [SerializeField] private Transform bulletSpawnPoint;

        protected override void Attack(Character target)
        {
            if (target is Enemy enemyTarget && enemyTarget != null && enemyTarget.IsAlive)
            {
                ShootBullet(enemyTarget);
            }
        }

        private void ShootBullet(Enemy target)
        {
            if (target == null || !target.IsAlive || bulletPrefab == null || bulletSpawnPoint == null) return;

            float flightTime = 0.3f;

            Vector3 predictedPos = target.transform.position + (target.transform.forward * target.CurrentSpeed * flightTime);
            GameObject bullet = Instantiate(bulletPrefab, bulletSpawnPoint.position, Quaternion.identity);

            bullet.transform.localScale = Vector3.one * 0.3f;

            bullet.transform.DOMove(predictedPos, flightTime)
            .SetEase(Ease.Linear)
            .SetLink(bullet)
            .OnComplete(() =>
            {
                if (this != null && IsAlive && target != null && target.IsAlive)
                    base.Attack(target);

                if (bullet != null) Destroy(bullet);
            });
        }
    }
}
