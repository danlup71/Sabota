module Samples.UnionCaseModules

// Same union: matching payload types can be paired, including cases with no payload.
module Orders =
    type Status =
        | Pending of string
        | Approved of string
        | Cancelled
        | Archived
        | RetryAfter of int
        | RetryWith of int

    let pending = Status.Pending "order-42"
    let approved = Status.Approved "order-42"
    let cancelled = Status.Cancelled
    let archived = Status.Archived
    let retryAfter = Status.RetryAfter 5
    let retryWith = Status.RetryWith 10

// These repeat case labels from Orders in a different module and union type.
module Shipments =
    type Status =
        | Pending of string
        | Approved of string

    let pending = Status.Pending "parcel-17"
    let approved = Status.Approved "parcel-17"

// Same union, but Pending and Approved have different payload types.
module DifferentPayloads =
    type Status =
        | Pending of string
        | Approved of int

    let pending = Status.Pending "job-9"
    let approved = Status.Approved 9

// Multi-field payloads are paired by their types; Returned and Discarded have none.
module Deliveries =
    type Destination =
        | AtHome of address: string * recipient: string
        | AtPickup of lockerId: string * recipient: string
        | Returned
        | Discarded

    let atHome = Destination.AtHome("12 Main St", "Sam")
    let atPickup = Destination.AtPickup("locker-3", "Sam")
    let returned = Destination.Returned
    let discarded = Destination.Discarded