using System.Collections.Immutable;
using Grimoire.GameRules.Compilation;

namespace Grimoire.GameRules.Tests.Compilation.Verified;

/// <summary>
/// One Verified case (design Decision 7): the card's name, its pins (each face's text digest under
/// <c>oracle-text</c> and tree digest under <c>oracle-tree</c>, and the card's records digest under
/// <c>oracle-records</c>), and its behavior, which asserts what the card does from its own expectations.
/// </summary>
internal sealed record VerifiedCase(string Name, ImmutableArray<string> TextDigests, ImmutableArray<string> TreeDigests, string RecordsDigest, Action Run);

/// <summary>
/// The Verified registry, by card name: a case for each of the 48 walk-fixture cards. It runs as
/// xUnit tests and inside the manifest builder, which records a covered card with a passing case as
/// <c>verified</c> in both manifests (design Decision 8). A grammar change that alters a card's tree
/// or records fails its case until the case and its pins change in the same change.
/// </summary>
internal static class VerifiedRegistry
{
    public static ImmutableSortedDictionary<string, VerifiedCase> Cases { get; } = ImmutableArray.Create<VerifiedCase>(
        new(
            "Plains",
            ["b104d8f700fd5f7b8089e5ef593f65ccd0b35154cfb50e9dd5527a774185b4ec"],
            ["9afd5a684ad4ba4c3e398d9ad3becd3fa289839d90bf3001e5174908993f0ad5"],
            "39a8c9ea75510383a95ff7236c1e79e28942522fc46ea574e794dffd88748761",
            static () => VerifiedCases.BasicLand("Plains", "W")),
        new(
            "Island",
            ["1875907e90601b89b018aff52b73d006fec1dc084856d8f9561218f48af7b220"],
            ["ef244c2552a3616e2e9bcdc97dd643188bb1ec98d9d807b11d6e3b5b947a9e64"],
            "91d3c3ebcd381d665b5498ec3d3db00b1d6358756c5ef40455e70cbd466909b8",
            static () => VerifiedCases.BasicLand("Island", "U")),
        new(
            "Swamp",
            ["6b364270f5dd700fb0bbe75fbbe255284baa8dd1495b221f7bc32311dc5d6540"],
            ["be5e37401518f120eba2e90a76f9481e489d3f704ee72c1f40478ff55b4cf350"],
            "7f1382e8f5c9533808e065bb0dff4623391098fd6009bc89310a5bb29083840a",
            static () => VerifiedCases.BasicLand("Swamp", "B")),
        new(
            "Mountain",
            ["aab568ef51c144259a6c8dff4f143a809f23a676e826a42b42ac14a416e18ee4"],
            ["746ea01e42f1edd1df6631d466dea29bd394747290595bd96617594e918bf143"],
            "f911be8b3eeb6b0707d46e091ec31fc440ec4a7cf8e4374d8834404c3b5d5c2b",
            static () => VerifiedCases.BasicLand("Mountain", "R")),
        new(
            "Forest",
            ["5ca454c927a5a18173f7297adb379f1058c2a05b6ebfac76f9451adc62ca5b5b"],
            ["c346fa55ac25a3232cabf86f7f0c53c49c03709091131836b666823abe5cae0b"],
            "17f9f08f63be913d9fd9541ee6b73b6b5fc03a821acd7c6dc0eb3538f297647b",
            static () => VerifiedCases.BasicLand("Forest", "G")),
        new(
            "Breeding Pool",
            ["dcf8e7e245792dd2ba08f570b0bcec98e61792a6793391ff1e7abbb35776ddde"],
            ["7b06dd6dd12e26754f6518b40339ab50b07812d4b1f228a5f1a5337c88647c23"],
            "d2a972a7e82b741757a2cc398f3ec169e15106a3241089bba57f49e52e4e8744",
            static () => VerifiedCases.ShockLand("Breeding Pool", "G", "U")),
        new(
            "Stomping Ground",
            ["6f1cc1eb521831a82f52190cc79ff46fd280b2e52fe3718fcf39fb5e472a7970"],
            ["a2d912249ddcf7b6abb422b9ba49183d5dcabd73fbc6b2f9dc87538412d20118"],
            "f91249443c4c78510cb7fbedb5ad8f047a87552738b10bf713acdf1ad96f0d8f",
            static () => VerifiedCases.ShockLand("Stomping Ground", "R", "G")),
        new(
            "Hallowed Fountain",
            ["6d02b5703170209b9af0c325ad1a40844a8d4cd22b66b8482ccba4046a796ae1"],
            ["08261c81985b86af2670a26e166ff5e8885c2c557288602390fa058590686129"],
            "f8d10eb6eed3a520036e3eb9ef3842a898b804ec3b9cf97dd719f225d4f391bb",
            static () => VerifiedCases.ShockLand("Hallowed Fountain", "W", "U")),
        new(
            "Blood Crypt",
            ["9005b791446010e705ac712fa918170cef85851d718643ad1764a8ab5d855be4"],
            ["10776624ba05697f24377dcd2c7000699bd9404fa77e480a98108c18228d224a"],
            "398bf131564449f818dd5159e64e024d98fb473df85d6fc49134c12abd08d218",
            static () => VerifiedCases.ShockLand("Blood Crypt", "B", "R")),
        new(
            "Vineglimmer Snarl",
            ["650f650e7ca9188d31468da212609e5d1f43552ad416be1f5ffea0956ca580ec"],
            ["afe69b1e44bf81a3160aad4fa4140974f675b636c54fbe385e7d69a05d971dd7"],
            "b7c9cf912610ca92577620cc3ce1a6736f86c6d8c1cf59aa2d4253a4eeb22b19",
            static () => VerifiedCases.Snarl("Vineglimmer Snarl", "generated-scenario-basic-g", "G", "U")),
        new(
            "Shineshadow Snarl",
            ["d8938cf801c30fae326b41d4225fd3dc4b14d695af59b25dd8e8150de6f6e1b4"],
            ["0851f2e39fe3d335a781e168ae772a522841de4f0dade06f9e3a2368393be742"],
            "6362f2bd4b852755d348daf43ba7b092766fbbce173073c58b06c8801ce7ff7d",
            static () => VerifiedCases.Snarl("Shineshadow Snarl", "generated-scenario-basic-w", "W", "B")),
        new(
            "Temple of Enlightenment",
            ["ececa47d2091e8b9dc3da6d18c2a570a750112a0e58ea318867b13b31a15119a"],
            ["acd6cbe4c31462d7a8ea39a93afb5098c2f81eed1d0ebfcfa5b1d323f77023fb"],
            "c659c03bbc88cf3488d35b0cbd19e34587b1c072729f1a81ac2bb73c37323246",
            static () => VerifiedCases.Temple("Temple of Enlightenment", "W", "U")),
        new(
            "Temple of Malady",
            ["8cdae615ebcfe52a1dcc6b897f1f231e3a41987062e39213edf17b91b7b5a0fd"],
            ["9555c69ac4e5a8c714fc846162f0e6b82863a641320fdff4ff2bb67742c0c7bb"],
            "a12c8b26db7b6f699c21919184c4f69707f0bd653acc5a71eb3faad4b856d49a",
            static () => VerifiedCases.Temple("Temple of Malady", "B", "G")),
        new(
            "Bojuka Bog",
            ["90c78788605b0e60e899567111fbca8b749fef0853ef955b0c0574b6266dd544"],
            ["1b23284a1906e10721342791c1cbf718dbca29fc3e5d406203d8fee200aa7416"],
            "5e6843cdeba3805146035e7df67ff49585e3c0d31c95fe6818dfab9ed49bf946",
            static () => VerifiedCases.BojukaBog()),
        new(
            "Terramorphic Expanse",
            ["49cd693a08af8156b6c35485148405a40846b8bc7eabee539728824927b04e0b"],
            ["5941e9d9a3fb441dc3ac91d1ae534a126c36236e706c824126b0f973241fb3e5"],
            "cbf3838acf33723aa84df0e8bb280782b8985fd73dd641a61944391c7ea8b04e",
            static () => VerifiedCases.TerramorphicExpanse()),
        new(
            "Command Tower",
            ["91c2211a214e839aded99ab922a34fc88bc5da56e98edd3a398dc519ac0ef3c5"],
            ["8d0da84c208d94eb2d7fb23d9b4938632844e07338b23f6b7883869ea264a86c"],
            "84fb47ad7b18bd84f2f4b529709c5d8f84e3b4694fba72fd8a3475256311ffda",
            static () => VerifiedCases.CommanderMana("Command Tower", true)),
        new(
            "Rain-Slicked Copse",
            ["606abe4bb988e180bd2ad53a86f59316ee670e49e8a6fa826f1ae75e768c6aef"],
            ["f0d4c64bbd1d224ad806359f0f03409c43b12887baa6f4d62c3c316886e90687"],
            "4e4de25d47c54d1450559e0c555c8f8b16a09015c4eb81338133de9170dd4607",
            static () => VerifiedCases.RainSlickedCopse()),
        new(
            "Quandrix Campus",
            ["59bcb2055c819f65ac93089505f62703874910c803978dfcb8e48567e31f6ab3"],
            ["e43ad0eb45c7d6f273691e8d7586d068c045cf61152bba224d5aa181c3f6cc68"],
            "d0384f8956ff5ef26766a47ae29b115206376458f94d1610d44c1411af03375f",
            static () => VerifiedCases.QuandrixCampus()),
        new(
            "Sol Ring",
            ["424629ee8bf487ee985c9ddc4b488008ed5f95ce51b40329c11b402c8d4a513b"],
            ["90c10c7e3c4a0cea976e4eea8eabe3b977cfb2ef1e89e1d0c15371492bd6927e"],
            "bacd5562142ae316aa60b98e615e5b537b152fc3ab8e57043349316c8d8acc58",
            static () => VerifiedCases.SolRing()),
        new(
            "Arcane Signet",
            ["91c2211a214e839aded99ab922a34fc88bc5da56e98edd3a398dc519ac0ef3c5"],
            ["8d0da84c208d94eb2d7fb23d9b4938632844e07338b23f6b7883869ea264a86c"],
            "7e42935ce239e6f5113daed1d205dbe3c545ae7cc96d37d23cdc8b42c2569384",
            static () => VerifiedCases.CommanderMana("Arcane Signet", false)),
        new(
            "Fellwar Stone",
            ["318a5fe358f18d47047e4cdc2594de131256542f58aad205611f090a26d5fbe9"],
            ["ac6b788fd70b796a68351aa4f9192d9cf7d66447c36f15bf2a734345b89a062a"],
            "c9b18f64f70fc75d095354dece88eb23da4f8ebdf03e2a9d6e0a8fd58de0d2e1",
            static () => VerifiedCases.FellwarStone()),
        new(
            "Voltaic Key",
            ["811934f1ac1130e35cd9b90e352d63ea79bd0dffbfbfa731ed4d3d419df8b598"],
            ["150780c550da16a8b777b99f3ee15fdb90c9521546e92a40163a21e366a587ea"],
            "02e58efc67a36ab661dd9c46a9569c1f736a2d9f60fa4261d39f8a5025351b86",
            static () => VerifiedCases.VoltaicKey()),
        new(
            "Elvish Mystic",
            ["b037b71308dbcf696445565cfc6472456147d439ffca2bdb601a34458fdc206c"],
            ["6a80125ea5c441b3ed48dd472c342501e6052e6156a65e61237ec855f59932e5"],
            "7b5e46e2edbcda07f2cde244796f092c561e2f483ba45fe079fee4fca84144e8",
            static () => VerifiedCases.ElvishMystic()),
        new(
            "Grizzly Bears",
            ["6e1dfc6476b2fa35ac808d3fdc783a45ecb98bca14c94ab9a54e9f09d6eb619e"],
            ["a988bdc3db75567b6132b325e7ff8913503c4caf00d1184b1070898e4a842eb9"],
            "5416233a3d610b01def76a557dafa4e7599f27d905468fadf9860f95b4ec0153",
            static () => VerifiedCases.VanillaCreature("Grizzly Bears", 2, 2)),
        new(
            "Divination",
            ["a81a71c2c6b80f9873652f14b56ddbae4f12ebda2f992b59ae6b556fb5b8d92b"],
            ["c04d2159647f3c7c08c36a5ae7a365ce0d4b61196c83145b6d4d81abc6fbd002"],
            "6a8e08a29d8b6d4ba9c3b1201a61ce04b71d49e78132cd661be583e3c9b4027a",
            static () => VerifiedCases.Divination()),
        new(
            "Lightning Bolt",
            ["b1ef5b654edf388299a48087a38d2ac2f506c5eb4620e34642d7b319284ebc24"],
            ["1d5f95cae694f03f6eb247466cd307908161c93cc523248968ecfa439edd3e0e"],
            "31f72e6877590331a8ee33a267e0de9efc785695c17f0263e17876458d3dabfe",
            static () => VerifiedCases.LightningBolt()),
        new(
            "Murder",
            ["2bb27dafebbebb6d70fe99a4f1c697e3ba3bb71930aed579ba0e98840004e1f0"],
            ["92f16881fcad76013d1b075ace82486a438bca0c5a3e2603e93655e157f98e8a"],
            "feae988d23ff394eceedfb87565c90f63f6586d3bb6283aea7ea62525f8f752b",
            static () => VerifiedCases.Murder()),
        new(
            "Counterspell",
            ["57978ae140fe0302ad3a5a1ec2c9d726b03946f1ade711d35811708f91729b4d"],
            ["0ebb544b675135b13a776c95fd6349b87da8c363d76679b948b3b66c26bf1147"],
            "07086a0da7ddd8d8acc3765150de583216f7605570d661187abc8974a4348a71",
            static () => VerifiedCases.Counterspell()),
        new(
            "Night's Whisper",
            ["884dc7fa139200e43ae06e174d1abf0e8e235330e0c94d6a1bbe87efe479e664"],
            ["21f3328a792e350b17f47feec0632c14dda5c37f5d1e21e7c6b22267663c8599"],
            "3d1456dc5a5345a4cdf622da7c0a3071acf6e1178ce2cf35115c709b421f0cb8",
            static () => VerifiedCases.NightsWhisper()),
        new(
            "Stroke of Genius",
            ["2e24433a074a3d6d51e1c8226caeeda4e9eabf019dd8322366d1db4a0c0d19fd"],
            ["57223d16b701ed8b9a9d30d77867ccb19af1583d8ecde9b539bd0787f347d4f7"],
            "b747b08c86f7b0807ab5ad0d456adf7868636886a1822a1102e6778d9d60a3e3",
            static () => VerifiedCases.StrokeOfGenius()),
        new(
            "Swords to Plowshares",
            ["43891f1b7631257836660f3cce70e4ef634b1131f3d37b6afc44f82c12528392"],
            ["4c55459652178f80b1899d76db60ad931251a9290bde2b1f02451e117afdc2d4"],
            "fdf016450c9a2edaa5364a5ad53f2e5f1bb1808b38a5da7087606633619222a7",
            static () => VerifiedCases.SwordsToPlowshares()),
        new(
            "Infernal Grasp",
            ["44e69babac41793db12d71580dac36e17058dd522c3f511e83f6dcb311aab9cd"],
            ["f5b217b98790557bbfafb332dc86aa359cc7730cca391bf20da69dea1a2e36f7"],
            "90d181f0b1874bc39a3ad4771efad0246557275f2deb1ddd2053d7fd9aec4acd",
            static () => VerifiedCases.InfernalGrasp()),
        new(
            "Nature's Lore",
            ["133e9066e60b2bdb19c11684479b46790fca6b0359a5422d633b82edc12e107c"],
            ["a4e40159c4dd6f096ceda7ed0c279f61525298b0abe3d916f1d58d79e55d190d"],
            "aec193084650c4011f00192bf31d68116ccc6616520e72028ba022d6c658a2dc",
            static () => VerifiedCases.NaturesLore()),
        new(
            "Verdant Mantle",
            ["fec92094e4d3e684079ccd6f7a51dede63a0d702d2e104867b0c4bd3bd1613a4"],
            ["49cf867471d23d0072aa80315457021534ef11d27fa51c7d19c05ce19f657da3"],
            "75dc93d18f89051457be6fa7bc0c5ea0d476c9f7c0b4f4d72db61ba28c3e6e2c",
            static () => VerifiedCases.VerdantMantle()),
        new(
            "Archive Courier",
            ["60fd538b6c113e37b3ba08bc6d1aec71aef39644146aa4128b800de26ab45b6b"],
            ["71ba5329ca973f903e092e722c2a213a17d615634c10563d177f0db1a7db417b"],
            "68577cb7a2c524d041f144cceaf3e6f21e5b94f1932ea35792adaf57db8126ca",
            static () => VerifiedCases.ArchiveCourier()),
        new(
            "Skyline Gull",
            ["899cee1152c1c6a6f170f50116aed5ad57de1a0948ac4632cde4544e134f35de"],
            ["37e1a68fc6cc5b4b57c36ec73e53f0cdd5a3c4bbba5f3c41923e1e29ded0877a"],
            "30a5450f751f0da2af254f13faecf446f8b817db47d05582a76ba6182cde50ea",
            static () => VerifiedCases.SkylineGull()),
        new(
            "Simic Envoy",
            ["6e1dfc6476b2fa35ac808d3fdc783a45ecb98bca14c94ab9a54e9f09d6eb619e"],
            ["a988bdc3db75567b6132b325e7ff8913503c4caf00d1184b1070898e4a842eb9"],
            "2b992bfd8d8576ec9466b4b64752122391dcb25bad55bfbd3a0515bdcddd76f8",
            static () => VerifiedCases.VanillaCreature("Simic Envoy", 2, 2)),
        new(
            "Thornback Grazer",
            ["6e1dfc6476b2fa35ac808d3fdc783a45ecb98bca14c94ab9a54e9f09d6eb619e"],
            ["a988bdc3db75567b6132b325e7ff8913503c4caf00d1184b1070898e4a842eb9"],
            "5416233a3d610b01def76a557dafa4e7599f27d905468fadf9860f95b4ec0153",
            static () => VerifiedCases.VanillaCreature("Thornback Grazer", 2, 2)),
        new(
            "Kelp Strider",
            ["6e1dfc6476b2fa35ac808d3fdc783a45ecb98bca14c94ab9a54e9f09d6eb619e"],
            ["a988bdc3db75567b6132b325e7ff8913503c4caf00d1184b1070898e4a842eb9"],
            "7aa84c0d2bd0008fee529a305fb3d906155d66f9936b36b5e74d1fdcffcc2751",
            static () => VerifiedCases.VanillaCreature("Kelp Strider", 1, 2)),
        new(
            "Gruul Envoy",
            ["6e1dfc6476b2fa35ac808d3fdc783a45ecb98bca14c94ab9a54e9f09d6eb619e"],
            ["a988bdc3db75567b6132b325e7ff8913503c4caf00d1184b1070898e4a842eb9"],
            "80ceffb11f8c22a9f5e0105d687a63c864208974bfaa3942a1019cb4f86febdc",
            static () => VerifiedCases.VanillaCreature("Gruul Envoy", 2, 2)),
        new(
            "Cinder Hound",
            ["6e1dfc6476b2fa35ac808d3fdc783a45ecb98bca14c94ab9a54e9f09d6eb619e"],
            ["a988bdc3db75567b6132b325e7ff8913503c4caf00d1184b1070898e4a842eb9"],
            "e1440a3c33472dadb9983f92c571272ad3e0f7f1e41b0738e6ce23646626463b",
            static () => VerifiedCases.VanillaCreature("Cinder Hound", 2, 1)),
        new(
            "Ridge Boar",
            ["6e1dfc6476b2fa35ac808d3fdc783a45ecb98bca14c94ab9a54e9f09d6eb619e"],
            ["a988bdc3db75567b6132b325e7ff8913503c4caf00d1184b1070898e4a842eb9"],
            "06d100329a6d34f0231ef532867c03c33839351923b282000fd27077f431258d",
            static () => VerifiedCases.VanillaCreature("Ridge Boar", 3, 2)),
        new(
            "Azorius Envoy",
            ["6e1dfc6476b2fa35ac808d3fdc783a45ecb98bca14c94ab9a54e9f09d6eb619e"],
            ["a988bdc3db75567b6132b325e7ff8913503c4caf00d1184b1070898e4a842eb9"],
            "58c706fb897bcf1ad75068f61661e37e3f6d9130f1fda3bf38f1a3e2d0a1483c",
            static () => VerifiedCases.VanillaCreature("Azorius Envoy", 1, 3)),
        new(
            "Lantern Warden",
            ["6e1dfc6476b2fa35ac808d3fdc783a45ecb98bca14c94ab9a54e9f09d6eb619e"],
            ["a988bdc3db75567b6132b325e7ff8913503c4caf00d1184b1070898e4a842eb9"],
            "bc347e5617921048729d057a8a3aa2bc68ba0aedec32c7d32bca38b99fed90a7",
            static () => VerifiedCases.VanillaCreature("Lantern Warden", 1, 2)),
        new(
            "Harbor Sentinel",
            ["6e1dfc6476b2fa35ac808d3fdc783a45ecb98bca14c94ab9a54e9f09d6eb619e"],
            ["a988bdc3db75567b6132b325e7ff8913503c4caf00d1184b1070898e4a842eb9"],
            "adf9bb3f9263d103b1e46039812285196380f4bbc4b4f63add9b4df64411f6eb",
            static () => VerifiedCases.VanillaCreature("Harbor Sentinel", 2, 2)),
        new(
            "Rakdos Envoy",
            ["6e1dfc6476b2fa35ac808d3fdc783a45ecb98bca14c94ab9a54e9f09d6eb619e"],
            ["a988bdc3db75567b6132b325e7ff8913503c4caf00d1184b1070898e4a842eb9"],
            "641fe04b57afccdbb71579c41aa6685caaa8f387152f9e543c011a58a8a99d05",
            static () => VerifiedCases.VanillaCreature("Rakdos Envoy", 2, 1)),
        new(
            "Gravel Ghoul",
            ["6e1dfc6476b2fa35ac808d3fdc783a45ecb98bca14c94ab9a54e9f09d6eb619e"],
            ["a988bdc3db75567b6132b325e7ff8913503c4caf00d1184b1070898e4a842eb9"],
            "641fe04b57afccdbb71579c41aa6685caaa8f387152f9e543c011a58a8a99d05",
            static () => VerifiedCases.VanillaCreature("Gravel Ghoul", 2, 1)),
        new(
            "Ember Imp",
            ["6e1dfc6476b2fa35ac808d3fdc783a45ecb98bca14c94ab9a54e9f09d6eb619e"],
            ["a988bdc3db75567b6132b325e7ff8913503c4caf00d1184b1070898e4a842eb9"],
            "582d185c25e1a40ceebbc872d00d06b9107879c344f8f30b078248d2ec174726",
            static () => VerifiedCases.VanillaCreature("Ember Imp", 2, 2))
    ).ToImmutableSortedDictionary(static verified => verified.Name, static verified => verified, StringComparer.Ordinal);

    /// <summary>
    /// The case's result against the live compile: <c>PinMismatch</c> when a pin differs, else
    /// <c>Failed</c> when its behavior throws, else <c>Passed</c>.
    /// </summary>
    public static VerifiedCaseResult Evaluate(VerifiedCase verified, CompiledCard card)
    {
        ArgumentNullException.ThrowIfNull(verified);
        ArgumentNullException.ThrowIfNull(card);
        if (!verified.TextDigests.SequenceEqual(card.Faces.Select(static face => face.TextDigest), StringComparer.Ordinal) ||
            !verified.TreeDigests.SequenceEqual(card.Faces.Select(static face => face.TreeDigest), StringComparer.Ordinal) ||
            verified.RecordsDigest != card.RecordsDigest)
        {
            return VerifiedCaseResult.PinMismatch;
        }

        return EngineTemplateCases.Passes(new EngineTemplateCase(verified.Name, [], verified.Run)) ? VerifiedCaseResult.Passed : VerifiedCaseResult.Failed;
    }
}
