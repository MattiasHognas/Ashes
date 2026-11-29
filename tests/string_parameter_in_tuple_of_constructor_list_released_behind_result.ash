// expect: 160
// A string parameter stored in a tuple inside a constructor's list field: the arena tuple borrows it
// and the result's normalization retains the string of its own, so the function releases the
// parameter's reference behind its result.
import Ashes.Collection.List.length
type Ownership =
    | Borrowed
    | Consumed

type Payload =
    | Payload(List((Str, Ownership)), Int, List((Str, Ownership)))

let fresh (value: Str) = Payload([(value, Borrowed)])(7)([("wildcard", Consumed)])

let inspectFresh value =
    match fresh(value) with
        | Payload(values, number, _) -> length(values) + number

let recursive run remaining total =
    if remaining == 0
    then total
    else run(remaining - 1)(total + inspectFresh("fresh"))

0
|> run(20)
|> Ashes.Text.fromInt
|> Ashes.IO.print
