// expect: 20496 20496 20496 | 36096 40200 36096 | 48112 58112 49912 | 2032400 1875664 1821696
// A loop's back edge names a new value that a match or a let bound to the name of the parameter it
// replaces: a closure out of the round's own list, one over the old state, one over the old closure
// of that name, or the old closure itself. Another back edge hands the parameter on. The closure and
// the state are read in every later round, after 1,000 allocations. 0, 1, 2 and 120 rounds.
let recursive grown n (acc: Str) =
    if n == 0
    then acc
    else grown(n - 1)(acc + acc)

let tx i = grown(8)("t" + Ashes.Text.fromInt(i) + ",")

let cl s =
    given (u: Unit) -> s

let sf f = f(Unit)

let mk i =
    if i % 4 == 3
    then []
    else
        [i
        |> tx
        |> cl, i + 9
        |> tx
        |> cl]

let show v =
    v
    |> Ashes.Collection.List.map(sf)
    |> Ashes.Text.join(";")

let mks i =
    if i % 5 == 4
    then []
    else [mk(i), mk(i + 100), mk(i + 200)]

let recursive fill i acc =
    if i == 0
    then acc
    else fill(i - 1)("c" + Ashes.Text.fromInt(i) :: acc)

let churn n =
    []
    |> fill(n)
    |> Ashes.Collection.List.length

let hash s =
    (let n = Ashes.Text.byteLength(s)
    in
        n + 7 * Ashes.Text.byteLength("1"
        |> Ashes.Text.split(s)
        |> Ashes.Text.join("")))

let part (x: List(Unit -> Str)) =
    match x with
        | f :: _ ->
            [given (u: Unit) -> f(Unit) + "."]
        | [] -> []

let wrap (x: List(Unit -> Str)) =
    match x with
        | f :: _ ->
            given (u: Unit) -> f(Unit) + "!"
        | [] ->
            given (u: Unit) -> "none"

let more f =
    given (u: Unit) -> f(Unit) + "+"

let recursive matched i n sum (k: Unit -> Str) st =
    if i == n
    then
        Ashes.Text.fromInt(sum + hash(show(st)) + hash(k(Unit)))
    else
        let s =
            sum + churn(1000) + hash(show(st)) + hash(k(Unit))
        in
            match mks(i) with
                | (k :: _) :: x :: _ ->
                    x
                    |> part
                    |> matched(i + 1)(n)(s)(k)
                | _ -> matched(i + 1)(n)(s)(k)([k])

let recursive named i n sum (k: Unit -> Str) st =
    if i == n
    then
        Ashes.Text.fromInt(sum + hash(show(st)) + hash(k(Unit)))
    else
        let s =
            sum + churn(1000) + hash(show(st)) + hash(k(Unit))
        in
            match mks(i) with
                | _ :: x :: _ ->
                    if i % 5 == 0
                    then
                        let k = wrap(st)
                        in
                            x
                            |> part
                            |> named(i + 1)(n)(s)(k)
                    else
                        let st = part(x)
                        in named(i + 1)(n)(s)(k)(st)
                | _ ->
                    named(i + 1)(n)(s)(k)([i
                    |> tx
                    |> cl])

let recursive itself i n sum (k: Unit -> Str) st =
    if i == n
    then
        Ashes.Text.fromInt(sum + hash(show(st)) + hash(k(Unit)))
    else
        let s =
            sum + churn(1000) + hash(show(st)) + hash(k(Unit))
        in
            match mks(i) with
                | _ :: x :: _ ->
                    if i % 10 == 0
                    then
                        let k =
                            i
                            |> tx
                            |> cl
                        in
                            x
                            |> part
                            |> itself(i + 1)(n)(s)(k)
                    else
                        if i % 10 == 1
                        then
                            let k = more(k)
                            in
                                x
                                |> part
                                |> itself(i + 1)(n)(s)(k)
                        else
                            match [k] with
                                | k :: _ ->
                                    x
                                    |> part
                                    |> itself(i + 1)(n)(s)(k)
                                | [] -> itself(i + 1)(n)(s)(k)([k])
                | _ -> itself(i + 1)(n)(s)(k)(st)

let line n =
    matched(0)(n)(0)(cl("a"))(mk(900)) + " " + named(0)(n)(0)(cl("a"))(mk(900)) + " " + itself(0)(n)(0)(cl("a"))(mk(900))

Ashes.IO.print(line(0) + " | " + line(1) + " | " + line(2) + " | " + line(120))
