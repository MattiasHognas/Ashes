// expect: k5:k3,k2,k1,k0,k6,k7/k5:k2,k1,k0,k6,k7 | k5:k19,k7/k5:k18,k7 | k5:k6,k7/k5:k6,k7 | k19:k20/k16k16:k19,k20 | k18:k15,k7/k18:k15,k7 | k19:k22/k19:k21 | k19:/z | k19:/z | 1000
// A loop's successor is a pair answered by a let or by a match arm, with a pair over the state's parts inside it and a closure beside it: the inner pair is named, written in place, built by a match, shared, or new on some rounds.
let tx (i: Int) = "k" + Ashes.Text.fromInt(i)

let show (st: (Str, List(Str))) =
    match st with
        | (s, js) -> s + ":" + Ashes.Text.join(",")(js)

let last (st: ((Str, List(Str)), Int -> Str)) =
    match st with
        | (p, f) -> show(p) + "/" + f(1)

let rest (js: List(Str)) =
    match js with
        | _ :: r -> r
        | [] -> []

let recursive named (i: Int) (n: Int) (st: ((Str, List(Str)), Int -> Str)) =
    if i == n
    then last(st)
    else
        match st with
            | (q, _) ->
                named(i + 1)(n)(let p =
                    match q with
                        | (s, js) -> (s, tx(i) :: js)
                in
                    (p, given (j: Int) -> show(q)))

let recursive shorter (i: Int) (n: Int) (st: ((Str, List(Str)), Int -> Str)) =
    if i == n
    then last(st)
    else
        match st with
            | (q, _) ->
                shorter(i + 1)(n)(let p =
                    match q with
                        | (s, js) ->
                            (s, tx(i) :: (match js with
                                | _ :: r -> r
                                | [] -> []))
                in
                    let whole =
                        (p, given (j: Int) -> show(q))
                    in whole)

let recursive inPlace (i: Int) (n: Int) (st: ((Str, List(Str)), Int -> Str)) =
    if i == n
    then last(st)
    else
        match st with
            | (q, _) ->
                inPlace(i + 1)(n)(match q with
                    | (s, js) ->
                        ((s, js), given (j: Int) -> show(q)))

let recursive inArm (i: Int) (n: Int) (st: ((Str, List(Str)), Int -> Str)) =
    if i == n
    then last(st)
    else
        match st with
            | (q, f) ->
                inArm(i + 1)(n)(match q with
                    | (s, a :: js) ->
                        let p = (a, js)
                        in
                            (p, given (j: Int) -> s + show(q))
                    | (s, []) -> ((tx(i), [s, tx(i + 1), tx(i + 2)]), f))

let recursive whole (i: Int) (n: Int) (st: ((Str, List(Str)), Int -> Str)) =
    if i == n
    then last(st)
    else
        match st with
            | (q, _) ->
                whole(i + 1)(n)(let p =
                    if i % 3 == 0
                    then
                        match q with
                            | (s, js) -> (tx(i), s :: rest(js))
                    else q
                in
                    (p, given (j: Int) -> show(p)))

let recursive bound (i: Int) (n: Int) (st: ((Str, List(Str)), Int -> Str)) =
    if i == n
    then last(st)
    else
        match st with
            | (q, _) ->
                let next =
                    match q with
                        | (s, js) ->
                            ((s, tx(i) :: rest(js)), given (j: Int) -> show(q))
                in
                    if i % 4 == 3
                    then
                        bound(i + 1)(n)(((tx(i), []), given (j: Int) -> last(next)))
                    else bound(i + 1)(n)(next)

let recursive kept (i: Int) (n: Int) (st: ((Str, List(Str)), Int -> Str)) =
    if i == n
    then last(st)
    else
        match st with
            | (q, f) ->
                kept(i + 1)(n)(if i % 3 == 0
                then (q, f)
                else
                    if i % 3 == 1
                    then ((tx(i), []), f)
                    else
                        (q, given (j: Int) -> f(j)))

let start (i: Int) =
    ((tx(i), [tx(i + 1), tx(i + 2)]), given (j: Int) -> "z")

let recursive burn n acc =
    if n == 0
    then acc
    else burn(n - 1)(tx(n) :: acc)

let shown =
    [5
    |> start
    |> named(0)(4), 5
    |> start
    |> shorter(0)(20), 5
    |> start
    |> inPlace(0)(20), 5
    |> start
    |> inArm(0)(21), 5
    |> start
    |> whole(0)(20), 5
    |> start
    |> bound(0)(23), 5
    |> start
    |> kept(0)(20), 5
    |> start
    |> kept(0)(21)]

let noise =
    []
    |> burn(1000)
    |> Ashes.Collection.List.length

Ashes.IO.print(Ashes.Text.join(" | ")(shown) + " | " + Ashes.Text.fromInt(noise))
