// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：50c2fb7
using System;
using System.Collections.Generic;

namespace PioneerFramework.Megastructures
{
    /// <summary>
    /// 瓦片生成器注册表（"专业逻辑块"的登记处）。
    ///
    /// 分工：Core 只认识这个注册表与声明；真正的造地逻辑由各 mod / 适配层注册进来，
    /// 所以"行星表面 / 环带 / 将来的甲板"都是不同生成器，框架侧零改动。
    /// 注册是公开的（与 backend provider 同款），外部 mod 可以加自己的生成器。
    /// </summary>
    public sealed class StructureTileGeneratorRegistry
    {
        /// <summary>声明里引用了没注册的生成器（数据层照读，运行时才在这里失败）。</summary>
        public const string GeneratorMissing = "TileGeneratorMissing";

        /// <summary>生成器 id 为空 / 重复注册。</summary>
        public const string InvalidGenerator = "InvalidTileGenerator";

        private readonly Dictionary<string, ITileGenerator> generators =
            new Dictionary<string, ITileGenerator>(StringComparer.Ordinal);

        /// <summary>已注册的生成器 id（供 UI/日志枚举）。</summary>
        public IReadOnlyList<string> KnownIds
        {
            get
            {
                var list = new List<string>(generators.Keys);
                list.Sort(StringComparer.Ordinal);
                return list;
            }
        }

        /// <summary>注册一个生成器；重复 id 直接拒绝（后注册的不得悄悄覆盖先注册的）。</summary>
        public FrameworkResult Register(ITileGenerator generator)
        {
            if (generator == null || string.IsNullOrWhiteSpace(generator.Id))
            {
                return FrameworkResult.Reject(InvalidGenerator, "empty id");
            }
            if (generators.ContainsKey(generator.Id))
            {
                return FrameworkResult.Reject(InvalidGenerator, "duplicate id: " + generator.Id);
            }
            generators[generator.Id] = generator;
            return FrameworkResult.Ok(generator.Id);
        }

        public ITileGenerator? Find(string? generatorId)
        {
            if (string.IsNullOrEmpty(generatorId))
            {
                return null;
            }
            return generators.TryGetValue(generatorId!, out ITileGenerator? generator) ? generator : null;
        }

        /// <summary>对一条声明做"查表 + 生成器自校验"，失败给稳定错误码。</summary>
        public FrameworkResult Validate(NodeTileDeclaration declaration)
        {
            if (declaration == null)
            {
                return FrameworkResult.Reject(InvalidGenerator, "null declaration");
            }
            ITileGenerator? generator = Find(declaration.GeneratorId);
            if (generator == null)
            {
                return FrameworkResult.Reject(GeneratorMissing, declaration.GeneratorId ?? "");
            }
            return generator.Validate(declaration);
        }
    }
}
