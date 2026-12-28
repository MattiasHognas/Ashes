// expect: 20488 20496 20504 | 50440 29961 29977 | 58104 37633 37657 | 926408 1932899 2872212
// A loop over a state the round's match makes, beside a list some rounds put the state on. A closure
// parameter is made over a part of a state on that list, is a closure of such a state itself, or is
// handed on to a third parameter, and is called one, two and up to fifty rounds after the state it
// was read out of was replaced, with 1,000 allocations in each round. 120 rounds; texts of 2 KB.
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

let headOf (x: List(Unit -> Str)) =
    match x with
        | f :: _ -> f
        | [] ->
            given (u: Unit) -> "none"

let recursive kept (i: Int) (n: Int) (sum: Int) st acc =
    if i == n
    then
        Ashes.Text.fromInt(sum + hash(st :: acc
        |> Ashes.Collection.List.map(show)
        |> Ashes.Text.join("#")))
    else
        match mks(i) with
            | _ :: x :: _ ->
                if i % 50 == 0
                then
                    kept(i + 1)(n)(sum + churn(1000) + hash(show(st)))(part(x))(st :: acc)
                else
                    kept(i + 1)(n)(sum + churn(1000) + hash(show(st)))(part(x))(acc)
            | _ ->
                kept(i + 1)(n)(sum + churn(1000) + hash(show(st)))(st)(acc)

let recursive wrapped (i: Int) (n: Int) (sum: Int) st acc (k: Unit -> Str) =
    if i == n
    then
        Ashes.Text.fromInt(sum + hash(show(st)) + Ashes.Collection.List.length(acc) + hash(k(Unit)))
    else
        let s =
            sum + churn(1000) + hash(show(st)) + hash(k(Unit))
        in
            match mks(i) with
                | _ :: x :: _ ->
                    if i % 50 == 0
                    then
                        wrapped(i + 1)(n)(s)(part(x))(st :: acc)(k)
                    else
                        if i % 7 == 0
                        then
                            match acc with
                                | a :: _ ->
                                    a
                                    |> wrap
                                    |> wrapped(i + 1)(n)(s)(part(x))(acc)
                                | [] ->
                                    wrapped(i + 1)(n)(s)(part(x))(acc)(k)
                        else
                            wrapped(i + 1)(n)(s)(part(x))(acc)(k)
                | _ -> wrapped(i + 1)(n)(s)(st)(acc)(k)

let recursive handed (i: Int) (n: Int) (sum: Int) st acc (k: Unit -> Str) (r: Unit -> Str) =
    if i == n
    then
        Ashes.Text.fromInt(sum + hash(show(st)) + Ashes.Collection.List.length(acc) + hash(k(Unit)) + hash(r(Unit)))
    else
        let s =
            sum + churn(1000) + hash(show(st)) + hash(k(Unit)) + hash(r(Unit))
        in
            match mks(i) with
                | _ :: x :: _ ->
                    if i % 10 == 0
                    then
                        handed(i + 1)(n)(s)(part(x))(st :: acc)(k)(r)
                    else
                        if i % 2 == 0
                        then
                            match acc with
                                | a :: _ ->
                                    handed(i + 1)(n)(s)(part(x))(acc)(headOf(a))(k)
                                | [] ->
                                    handed(i + 1)(n)(s)(part(x))(acc)(headOf(st))(r)
                        else
                            handed(i + 1)(n)(s)(part(x))(acc)(k)(r)
                | _ -> handed(i + 1)(n)(s)(st)(acc)(k)(r)

let line n =
    kept(0)(n)(0)(mk(900))([]) + " " + wrapped(0)(n)(0)(mk(900))([])(cl("a")) + " " + handed(0)(n)(0)(mk(900))([])(cl("a"))(cl("b"))

Ashes.IO.print(line(0) + " | " + line(1) + " | " + line(2) + " | " + line(120))
