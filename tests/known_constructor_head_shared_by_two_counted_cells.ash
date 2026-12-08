// expect: v1,w2,unknown,v4,|v1,w2,v4, 1000
// A let-bound constructor of a type with several constructors, built in the arena, heads two
// reference-counted accumulator cells (`k :: acc`, `k :: other`): each cell's copy takes its own
// references to the field, and the retain the arena constructor took is released once, so both
// lists still read the label, out of a fresh table released after the call, after 1,000 further
// allocations.
type Resolution =
    | Known(Str)
    | Aliased(Str)
    | Unknown

let recursive lookupR (label: Str) (entries: List((Str, Str))) =
    match entries with
        | [] -> None
        | (k, v) :: tail ->
            if k == label
            then Some(v)
            else lookupR(label)(tail)

let table (n: Int) = [("a", "v" + Ashes.Text.fromInt(n)), ("b", "w" + Ashes.Text.fromInt(n + 1)), ("d", "v" + Ashes.Text.fromInt(n + 3))]

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let recursive resolveAll (keys: List(Str)) (known: List((Str, Str))) (acc: List(Resolution)) (other: List(Resolution)) =
    match keys with
        | [] -> (acc, other)
        | key :: rest ->
            match lookupR(key)(known) with
                | Some(label) ->
                    let k = Known(label)
                    in resolveAll(rest)(known)(k :: acc)(k :: other)
                | None -> resolveAll(rest)(known)(Unknown :: acc)(other)

let recursive render (rs: List(Resolution)) (out: Str) =
    match rs with
        | [] -> out
        | Known(l) :: rest -> render(rest)(out + l + ",")
        | Aliased(l) :: rest -> render(rest)(out + l + ",")
        | Unknown :: rest -> render(rest)(out + "unknown,")

let resolved =
    resolveAll(["d", "c", "b", "a"])(table(1))([])([])

let churned = churn(1000)([])

match resolved with
    | (a, b) -> Ashes.IO.print(render(a)("") + "|" + render(b)("") + " " + Ashes.Text.fromInt(churned))
