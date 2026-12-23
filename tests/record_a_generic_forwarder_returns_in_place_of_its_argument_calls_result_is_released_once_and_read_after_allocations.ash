// expect: 0,7,15,750000;0,7,15,750000;0,7,14,700000;0,3,7,500000;0,3,7,500000;0,7,15,750000;0,3,7,500000;375,375,350,248
// A generic forwarder is asked for its record result by a caller that cannot name it, and passes the
// request on to the call of its argument. It then returns that call's result on even rounds only
// (`byTurns`), after binding it (`readFirst`), or never (`dropped`), handing back the record it
// captured instead; `own` makes its record itself. Each result is released exactly once, in loops of
// 0, 1, 2 and 100,000 rounds, and fifty kept ones are read after 1,000 further allocations.
type R =
    | name: Str
    | n: Int

let byTurns f x =
    given (u) ->
        if u % 2 == 0
        then f(x)
        else x

let readFirst f x =
    given (u) ->
        let r = f(x)
        in
            if u % 2 == 0
            then r
            else x

let dropped f x =
    given (u) ->
        let r = f(x)
        in x

let own (s: Str) (u: Int) = R(name = s + "?", n = u % 7)

let bump (r: R) = r with name = r.name + "!"

let a = byTurns(bump)(R(name = "used", n = 3))

let b = readFirst(bump)(R(name = "used", n = 3))

let c = dropped(bump)(R(name = "used", n = 3))

let d = own("o")

let size (r: R) = Ashes.Text.byteLength(r.name) + r.n

let recursive use (t: Int -> R) (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        use(t)(n - 1)(acc + size(t(n)))

let recursive useA (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        useA(n - 1)(acc + size(a(n)))

let recursive useB (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        useB(n - 1)(acc + size(b(n)))

let recursive useC (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        useC(n - 1)(acc + size(c(n)))

let recursive useD (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        useD(n - 1)(acc + size(d(n)))

let recursive useOwn (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        useOwn(n - 1)(acc + size(own("o")(n)))

let recursive keep (t: Int -> R) (n: Int) (acc: List(R)) =
    if n == 0
    then acc
    else keep(t)(n - 1)(t(n) :: acc)

let recursive filler n acc =
    if n == 0
    then acc
    else filler(n - 1)((n, n + 1, n + 2) :: acc)

let recursive sizes (rs: List(R)) (acc: Int) =
    match rs with
        | [] -> acc
        | r :: rest -> sizes(rest)(acc + size(r))

let kept (t: Int -> R) =
    (let rs = keep(t)(50)([])
    in
        let w = filler(1000)([])
        in sizes(rs)(0) + Ashes.Collection.List.length(w) - 1000)

let row (f: Int -> Int -> Int) =
    Ashes.Text.fromInt(f(0)(0)) + "," + Ashes.Text.fromInt(f(1)(0)) + "," + Ashes.Text.fromInt(f(2)(0)) + "," + Ashes.Text.fromInt(f(100000)(0))

Ashes.IO.print(row(useA) + ";" + row(useB) + ";" + row(useC) + ";" + row(useD) + ";" + row(useOwn) + ";" + row(use(a)) + ";" + row(use(d)) + ";" + Ashes.Text.fromInt(kept(a)) + "," + Ashes.Text.fromInt(kept(b)) + "," + Ashes.Text.fromInt(kept(c)) + "," + Ashes.Text.fromInt(kept(d)))
