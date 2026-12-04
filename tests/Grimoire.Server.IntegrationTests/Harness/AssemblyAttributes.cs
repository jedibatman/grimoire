using Grimoire.Server.IntegrationTests.Harness;

// Start the longest test collections first, so the slowest ones are not the tail of the run.
[assembly: TestCollectionOrderer(typeof(LongestFirstCollectionOrderer))]
