// expect: 42t1000
// A constrained function aliased by a let in a constrained function (`let p = pairUp in (p, x + x)`)
// and returned in an arena tuple: the tuple holds the arena copy of the counted closure the
// alias applied, which is released; the closure is called after 1,000 further allocations.
let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let pairUp x = (x + x, "t")

let keep f = f

let aliased x =
    (let p = pairUp
    in (p, x + x))

let kept = aliased(1)

let noise = churn(1000)([])

match kept with
    | (f, w) ->
        match f(20) with
            | (v, t) ->
                Ashes.IO.print(Ashes.Text.fromInt(v + w) + t + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)))
