using Xunit;

// libghostty-vt terminals and the raw snapshot/search ABI hold process-wide native
// state; serialize the suite so tests never race native handles.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
