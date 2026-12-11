// RecipeTuningMath.cs — 配方面板数值规范化与任选组等热量联动

using System;
using UnityEngine;

namespace MoreFood_KFC
{
    internal static class RecipeTuningMath
    {
        internal const float Eps = 0.000001f;

        // 解析输入为合法正数；空/非法/0 回落 fallback，避免写出 0 千克原料
        internal static float Kg(string s, float fallback)
        {
            float v;
            if (!float.TryParse(s, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out v)) return fallback;
            if (float.IsNaN(v) || float.IsInfinity(v) || v <= 0f) return fallback;
            return Round6(v);
        }

        // 输入的用量是否合法：能解析且大于 0
        internal static bool IsKg(string s)
        {
            float v;
            if (!float.TryParse(s, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out v)) return false;
            return !float.IsNaN(v) && !float.IsInfinity(v) && v > 0f;
        }

        // 整数钳制：k 1~10，b 0~2000 步进 100，time >0
        internal static int K(string s, int fallback)
        {
            int v;
            if (!int.TryParse(s, out v)) return fallback;
            return Mathf.Clamp(v, 1, 10);
        }

        internal static int Bonus(string s, int fallback)
        {
            int v;
            if (!int.TryParse(s, out v)) return fallback;
            v = Mathf.Clamp(v, 0, 2000);
            return Mathf.RoundToInt(v / 100f) * 100;
        }

        internal static int Time(string s, int fallback)
        {
            int v;
            if (!int.TryParse(s, out v)) return fallback;
            return Mathf.Max(1, v);
        }

        // 食物品质：先取整再钳制 -1~6，非法输入回落原值
        internal static int Quality(string s, int fallback)
        {
            float f;
            if (!float.TryParse(s, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out f)) return fallback;
            if (float.IsNaN(f) || float.IsInfinity(f)) return fallback;
            return Mathf.Clamp(Mathf.RoundToInt(f), -1, 6);
        }

        internal static float Round6(float v)
        {
            return Mathf.Round(v * 1000000f) / 1000000f;
        }

        // 单份千卡 = kg × kcal/kg（不算 k 与 b）
        internal static float Kcal(float kg, float kcalPerKg)
        {
            return Round6(kg * kcalPerKg);
        }

        // 接近整数则取整数，否则六位小数
        internal static float NiceKg(float v)
        {
            if (v < 0f) v = 0f;
            float r = Mathf.Round(v);
            if (Mathf.Abs(v - r) < Eps) return r;
            return Round6(v);
        }

        // 任选组联动：只对有热量的候选按等千卡反算 kg；水、盐等无热量候选不参与同步，kg 保持原值
        // changed 本身无热量或新 kg 算不出正千卡时整组不同步，绝不给任何候选写 0
        internal static void SyncGroup(float[] kgs, float[] kcals, int changed, float newKg)
        {
            if (kgs == null || kcals == null || kgs.Length < 2 || kgs.Length != kcals.Length) return;
            if (changed < 0 || changed >= kgs.Length) return;
            float nk = NiceKg(newKg);
            if (nk <= Eps) return;
            kgs[changed] = nk;
            if (kcals[changed] <= Eps) return;
            float target = Kcal(nk, kcals[changed]);
            if (target <= Eps) return;
            for (int i = 0; i < kgs.Length; i++)
            {
                if (i == changed || kcals[i] <= Eps) continue;
                float v = NiceKg(target / kcals[i]);
                if (v > Eps) kgs[i] = v;
            }
        }

        // 组内展示用单份千卡（只统计有热量的候选，无热量平替不拉低平均值）
        internal static float GroupKcal(float[] kgs, float[] kcals)
        {
            if (kgs == null || kcals == null || kgs.Length == 0) return 0f;
            float sum = 0f;
            int n = 0;
            for (int i = 0; i < kgs.Length && i < kcals.Length; i++)
            {
                if (kcals[i] <= Eps) continue;
                sum += Kcal(kgs[i], kcals[i]);
                n++;
            }
            if (n == 0) return 0f;
            float avg = sum / n;
            float r = Mathf.Round(avg);
            return Mathf.Abs(avg - r) < Eps ? r : Round6(avg);
        }

        internal static string Fmt(float v)
        {
            float r = Mathf.Round(v);
            if (Mathf.Abs(v - r) < Eps) return ((int)r).ToString();
            return v.ToString("F6").TrimEnd('0').TrimEnd('.');
        }

        internal static string FmtKcal(float v)
        {
            float r = Mathf.Round(v);
            if (Mathf.Abs(v - r) < Eps) return ((int)r).ToString();
            return v.ToString("F2").TrimEnd('0').TrimEnd('.');
        }
    }
}
