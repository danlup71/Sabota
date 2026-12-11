namespace Samples.UnionCaseNamespaces

// These labels also appear in UnionCaseModules, but belong to another namespace and type.
type Status =
    | Pending of int
    | Approved of int

module Examples =
    let pending = Status.Pending 17
    let approved = Status.Approved 17