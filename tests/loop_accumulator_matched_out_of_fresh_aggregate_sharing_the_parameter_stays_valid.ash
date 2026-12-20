// Loop accumulators matched out of a tuple beside the parameter they grew from and out of a let-bound
// call result; the caller's seed and both results are read after 1,000 further allocations.
// expect: x1x2x1x2x1x2x1x2 x1x1x1x1x2x1x2x1x2x1x2 x1x2 1000
let recursive build n acc =
    if n == 0
    then acc
    else build(n - 1)("x" + Ashes.Text.fromInt(n) :: acc)

let recursive join xs acc =
    match xs with
        | [] -> acc
        | x :: rest -> join(rest)(acc + x)

let wrap xs = Some(xs)

let recursive grow i acc =
    if i == 0
    then acc
    else
        match (acc, build(2)(acc)) with
            | (old, more) ->
                grow(i - 1)(if Ashes.Collection.List.length(old) > 100
                then old
                else more)

let recursive viaLet i acc =
    if i == 0
    then acc
    else
        let r =
            acc
            |> build(1)
            |> wrap
        in
            match r with
                | Some(more) -> viaLet(i - 1)(more)
                | None -> acc

let recursive churn n acc =
    if n == 0
    then acc
    else
        churn(n - 1)(acc + Ashes.Text.length("y" + Ashes.Text.fromInt(n)) - Ashes.Text.length(Ashes.Text.fromInt(n)))

let seed = build(2)([])

let a = grow(3)(seed)

let b = viaLet(3)(a)

let c = churn(1000)(0)

Ashes.IO.print(join(a)("") + " " + join(b)("") + " " + join(seed)("") + " " + Ashes.Text.fromInt(c))
