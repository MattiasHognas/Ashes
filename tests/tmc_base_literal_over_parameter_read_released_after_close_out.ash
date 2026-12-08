// expect: 7:n2; 1:a;2:n4; 1:a;2:;9:n4; 1000
// A tail-modulo-cons producer's base literal built around a parameter's read (`[(slot, [target])]`)
// is copied onto the counted heap by the close-out, so the construction's retain of the read is
// withdrawn and the string is released with the result.

let recursive withSlotLoad (slot: Int) (target: Str) (loads: List((Int, List(Str)))) =
    match loads with
        | [] -> [(slot, [target])]
        | (candidate, temps) :: rest ->
            if candidate == slot
            then (candidate, target :: temps) :: rest
            else (candidate, temps) :: withSlotLoad(slot)(target)(rest)

let recursive names (i: Int) =
    if i == 0
    then []
    else "n" + Ashes.Text.fromInt(i) :: names(i - 1)

let pick (i: Int) =
    match names(3) with
        | _ :: second :: _ -> withSlotLoad(i)(second)([])
        | _ -> []

let pickInto (i: Int) =
    match names(4) with
        | first :: _ -> withSlotLoad(i)(first)([(1, ["a"]), (2, [])])
        | _ -> []

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let recursive render (xs: List((Int, List(Str)))) (out: Str) =
    match xs with
        | [] -> out
        | (slot, temps) :: rest -> render(rest)(out + Ashes.Text.fromInt(slot) + ":" + Ashes.Text.join(",")(temps) + ";")

let main (u: Int) =
    (let a = pick(7 + u)
    in
        let b = pickInto(2 + u)
        in
            let d = pickInto(9 + u)
            in
                let c = churn(1000)([])
                in render(a)("") + " " + render(b)("") + " " + render(d)("") + " " + Ashes.Text.fromInt(c))

0
|> main
|> Ashes.IO.print
