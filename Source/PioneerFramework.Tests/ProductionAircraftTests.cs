using System.Collections.Generic;
using PioneerFramework.Components;
using PioneerFramework.GroundAssembly;
using PioneerFramework.Launch;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// B6c 正式单 part 小飞机：category=thruster 自动引擎 + presets 罐/控制核心 + 发射条件。
    /// 用运行时 ShipPartDef 等价件验证装配器路径（XML 由 validate_config/游戏内目录覆盖）。
    /// </summary>
    public class ProductionAircraftTests
    {
        static ProductionAircraftTests() => ComponentRegistry.RegisterBuiltIns();

        private static ShipPartDef ProductionDef()
        {
            var tank = new PartComponentPreset { typeId = "PropellantTankComponentData" };
            tank.parameters.Add(new PartComponentPresetParam { key = "capacityKg", value = "600" });
            tank.parameters.Add(new PartComponentPresetParam { key = "propellant", value = "PF_Propellant_Chemical" });
            tank.parameters.Add(new PartComponentPresetParam { key = "massKg", value = "600" });
            return new ShipPartDef
            {
                defName = "PF_ShipPart_Aircraft_Test",
                label = "单part小飞机测试",
                category = "thruster",
                massKg = 1200f,
                boundsX = 2f, boundsY = 2f, boundsZ = 6f,
                exhaustVelocity = 1500f,
                massFlowRate = 5f,
                propellantDefName = "PF_Propellant_Chemical",
                tankCapacityKg = 600f,
                tankInitialKg = 600f,
                presets = new List<PartComponentPreset>
                {
                    tank,
                    new PartComponentPreset { typeId = "ControlCoreComponentData" },
                },
            };
        }

        [Fact]
        public void ProductionPart_BuildsEngineTankAndControlCore()
        {
            var def = ProductionDef();
            var spec = new RocketDesignSpec
            {
                CabinType = RocketCabinType.None,
                parts = new List<DesignPartSpec>
                {
                    new DesignPartSpec
                    {
                        defName = def.defName, category = def.category,
                        quantity = 1, parallelCount = 1, stageId = 0,
                    },
                },
                fuelAmount = 600f,
            };
            var parts = DesignPartAssembler.BuildParts(spec, 40, 40, out _,
                name => name == def.defName ? def : null, includeUnknownDefs: false, includeCabin: false);
            Assert.Single(parts);
            var part = parts[0];
            var engine = part.GetComponent<EngineComponentData>();
            var tank = part.GetComponent<PropellantTankComponentData>();
            var control = part.GetComponent<ControlCoreComponentData>();
            Assert.NotNull(engine);
            Assert.NotNull(tank);
            Assert.NotNull(control);
            Assert.Equal(1500f, engine!.exhaustVelocity, 6);
            Assert.Equal(5f, engine.massFlowRate, 6);
            Assert.Equal(600.0, tank!.capacityKg, 6);
            Assert.Equal(600.0, tank.massKg, 6);
        }

        [Fact]
        public void ProductionPart_PassesNoMapLaunchConditions()
        {
            var def = ProductionDef();
            var spec = new RocketDesignSpec
            {
                CabinType = RocketCabinType.None,
                parts = new List<DesignPartSpec>
                {
                    new DesignPartSpec
                    {
                        defName = def.defName, category = def.category,
                        quantity = 1, parallelCount = 1, stageId = 0,
                    },
                },
                fuelAmount = 600f,
            };
            var errors = RocketLaunchConditions.Validate(spec, null, debug: false);
            Assert.Empty(errors);
        }
    }
}
