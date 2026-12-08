// expect: v1,w2,unknown,v4,|v1,w2,unknown,v4, 1000
// A constructor of a type with several constructors, built in the arena as the head of a
// reference-counted accumulator cell (`Known(label) :: acc`), is copied into the counted cell; the
// retain the arena constructor took for `label` is released after that copy. The labels come out of
// a fresh table released right after the call and are read after further allocations.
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

let recursive resolveAll (keys: List(Str)) (known: List((Str, Str))) (acc: List(Resolution)) =
    match keys with
        | [] -> acc
        | key :: rest ->
            match lookupR(key)(known) with
                | Some(label) ->
                    if key == "b"
                    then resolveAll(rest)(known)(Aliased(label) :: acc)
                    else resolveAll(rest)(known)(Known(label) :: acc)
                | None -> resolveAll(rest)(known)(Unknown :: acc)

let recursive render (rs: List(Resolution)) (out: Str) =
    match rs with
        | [] -> out
        | Known(l) :: rest -> render(rest)(out + l + ",")
        | Aliased(l) :: rest -> render(rest)(out + l + ",")
        | Unknown :: rest -> render(rest)(out + "unknown,")

let resolved =
    resolveAll(["d", "c", "b", "a"])(table(1))([])

let churned = churn(1000)([])

Ashes.IO.print(render(resolved)("") + "|" + render(resolved)("") + " " + Ashes.Text.fromInt(churned))
