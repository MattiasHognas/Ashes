// A function constrained by a trait requirement (its unannotated argument is compared with `!=`)
// returns a tuple of the contract's types, one arm building it and another returning static
// values. Called with its dictionary resolved at the call, and from another constrained function
// that threads its own dictionary through, the call takes the result over as its own instead of
// leaving it to nobody.
// expect: 10 10 0
type Use =
    | parameter: Int
    | path: List(Str)

type Flow =
    | SourceFlow(List(Use), List(Use))
    | UnknownFlow

let analyze selected (n: Int) =
    if selected != []
    then ([(n, "d" + Ashes.Text.fromInt(n))], SourceFlow([Use(parameter = n, path = ["p" + Ashes.Text.fromInt(n)])])([]))
    else ([], UnknownFlow)

let measure selected (n: Int) =
    (let analysis = analyze(selected)(n)
    in
        let demands =
            match analysis with
                | (timing, _flow) -> timing
        in
            let flow =
                match analysis with
                    | (_timing, selectedFlow) -> selectedFlow
            in
                match flow with
                    | UnknownFlow -> 0
                    | _ -> Ashes.Collection.List.length(demands))

let forwarded selected (n: Int) = measure(selected)(n) + measure(selected)(n + 1) / 2

let emptyAfter (k: Int) =
    match [k] with
        | _first :: rest -> rest
        | [] -> []

let recursive rounds (k: Int) (direct: Int) (threaded: Int) (empty: Int) =
    if k == 0
    then Ashes.Text.fromInt(direct) + " " + Ashes.Text.fromInt(threaded) + " " + Ashes.Text.fromInt(empty)
    else
        rounds(k - 1)(direct + measure([k])(k))(threaded + forwarded([k, 1])(k))(empty + measure(emptyAfter(k))(k))

0
|> rounds(10)(0)(0)
|> Ashes.IO.print
