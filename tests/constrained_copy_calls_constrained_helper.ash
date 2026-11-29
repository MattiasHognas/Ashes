// A constrained function (its unannotated argument is compared with `!=`) whose body uses an
// arithmetic operator is lowered as a copy at the concrete type of a call from another function.
// The copy calls a second constrained function: that call's dictionaries are built from the
// callee's own requirements, which the copy must collect even though its own are resolved.
// expect: 2 3 20 30
type Use =
    | parameter: Int
    | path: List(Str)

type Flow =
    | SourceFlow(List(Use), List(Use))
    | UnknownFlow

let firstCount selected (n: Int) =
    if selected != []
    then Some(n)
    else None

let present selected (n: Int) =
    match firstCount(selected)(n) with
        | Some(found) -> found - n + 2
        | None -> 0

let analyze selected (n: Int) =
    if selected != []
    then ([(n, "d" + Ashes.Text.fromInt(n))], SourceFlow([Use(parameter = n, path = ["p" + Ashes.Text.fromInt(n)])])([]))
    else ([], UnknownFlow)

let measure selected (n: Int) =
    match analyze(selected)(n) with
        | (demands, SourceFlow(uses, _captures)) -> Ashes.Collection.List.length(demands) + Ashes.Collection.List.length(uses)
        | (_demands, UnknownFlow) -> 0

let forwarded selected (n: Int) = measure(selected)(n) + measure(selected)(n + 1) / 2

let go (k: Int) = present([k])(k)

let recursive rounds (k: Int) (direct: Int) (threaded: Int) =
    if k == 0
    then Ashes.Text.fromInt(direct) + " " + Ashes.Text.fromInt(threaded)
    else rounds(k - 1)(direct + measure([k])(k))(threaded + forwarded([k, 1])(k))

Ashes.Text.fromInt(go(3)) + " " + Ashes.Text.fromInt(go(2) + 1) + " " + rounds(10)(0)(0) |> Ashes.IO.print
