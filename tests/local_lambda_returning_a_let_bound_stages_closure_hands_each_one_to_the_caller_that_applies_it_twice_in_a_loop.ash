// expect: 0,12,24,1977790;0,12,24,1977790;682
// A local lambda returns the closure a let-bound curry stage builds (`given (m) -> g(m)`), directly
// or from either branch of an `if`, and its caller applies it twice and returns both closures in a
// tuple. Each closure, the stage and the list it read are released: in a loop of 0, 1, 2 and
// 100,000 rounds, and with a hundred closures kept in a list and read after 1,000 further
// allocations.
let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) + "-filler-filler-filler" :: acc)

let pair (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h + "#"
            | [] -> "none"
    in
        let mk (k: Int) (y: Int) =
            let own = Ashes.Text.fromInt(k + y) + "p"
            in
                given (x) -> Ashes.Text.fromInt(x + k + y) + tag + own
        in mk(1))

let viaLambda (n: Int) =
    (let src = ["l" + Ashes.Text.fromInt(n)]
    in
        let g = pair(src)
        in
            let ap =
                given (m) -> g(m)
            in (ap(2), ap(3)))

let viaChoice (n: Int) =
    (let src = ["l" + Ashes.Text.fromInt(n)]
    in
        let g = pair(src)
        in
            let ap =
                given (m) ->
                    if m > 2
                    then g(m)
                    else g(m + 1)
            in (ap(2), ap(3)))

let recursive use (make: Int -> (Int -> Str, Int -> Str)) (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        match make(n) with
            | (f, h) ->
                use(make)(n - 1)(acc + Ashes.Text.byteLength(f(1)) + Ashes.Text.byteLength(h(1)))

let recursive keepAll (n: Int) (acc: List(Int -> Str)) =
    if n == 0
    then acc
    else
        match viaLambda(n) with
            | (f, h) -> keepAll(n - 1)(f :: h :: acc)

let recursive callAll (fs: List(Int -> Str)) (total: Int) =
    match fs with
        | [] -> total
        | f :: rest ->
            callAll(rest)(total + Ashes.Text.byteLength(f(1)))

let kept =
    (let fs = keepAll(50)([])
    in
        let filler = churn(1000)([])
        in callAll(fs)(0) + filler - 1000)

let row (make: Int -> (Int -> Str, Int -> Str)) =
    Ashes.Text.fromInt(use(make)(0)(0)) + "," + Ashes.Text.fromInt(use(make)(1)(0)) + "," + Ashes.Text.fromInt(use(make)(2)(0)) + "," + Ashes.Text.fromInt(use(make)(100000)(0))

Ashes.IO.print(row(viaLambda) + ";" + row(viaChoice) + ";" + Ashes.Text.fromInt(kept))
