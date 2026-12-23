// expect: used!0 0,8,16,15578,8-4500;0,9,18,16578,10-4500;0,9,18,16578,10-4500;0,4,8,7792,0-4500;0,8,16,12986,8-4500;0,9,18,16578,10-4500;0,4,9,6396,5-4500;1016578
// A generic function returns the list a closure parameter's call made. Its caller names the
// function but not the closure: it asks for the whole list, and releases it once. The closure
// conses a made value, conses a literal over one, conses a made value under one, returns its own
// parameter, returns either, returns a list a local names, returns a list it captured, and returns a
// list of tuples. Run 0, 1, 2 and 1,000 times, and read after 1,000 further allocations.
type R =
    | Name(Str)
    | Jobs(List(Str))
    | Two(Str, List(Str))

// A list holds two closures a helper made over a function; one is called first.
let thunk f x =
    given (u: Int) -> f(x) + Ashes.Text.fromInt(u)

let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let shownThunk =
    match storedThunks with
        | t :: _ -> Ashes.IO.write(t(0) + " ")
        | [] -> Ashes.IO.write("none ")

let mk (v: Int) =
    (let s = Ashes.Text.fromInt(v)
    in
        if v % 2 == 0
        then Jobs([s, s + "j"])
        else Two(s + "t")([s]))

let size a =
    match a with
        | Name(s) -> Ashes.Text.byteLength(s)
        | Jobs(js) ->
            js
            |> Ashes.Text.join(",")
            |> Ashes.Text.byteLength
        | Two(s, js) -> Ashes.Text.byteLength(s + ":" + Ashes.Text.join(",")(js))

let recursive all xs acc =
    match xs with
        | [] -> acc
        | x :: rest -> all(rest)(acc + size(x))

let recursive allPairs xs acc =
    match xs with
        | [] -> acc
        | (n, x) :: rest -> allPairs(rest)(acc + n + size(x))

let through f (n: Int) (acc: List(R)) = f(n)(acc)

let throughPairs f (n: Int) (acc: List((Int, R))) = f(n)(acc)

let made (n: Int) (acc: List(R)) =
    (let x = mk(n)
    in x :: acc)

let over (n: Int) (acc: List(R)) =
    (let x = mk(n)
    in Name("q") :: x :: acc)

let under (n: Int) (acc: List(R)) = Name("q") :: mk(n) :: acc

let same (_n: Int) (acc: List(R)) = acc

let either (n: Int) (acc: List(R)) =
    if n % 3 == 0
    then acc
    else mk(n) :: acc

let named (n: Int) (acc: List(R)) =
    (let made2 = under(n)(acc)
    in made2)

let holding (held: List(R)) (n: Int) (acc: List(R)) =
    if n % 2 == 0
    then held
    else acc

let paired (n: Int) (acc: List((Int, R))) =
    (let x = mk(n)
    in (n, x) :: acc)

let recursive use f (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        use(f)(n - 1)(acc + all(through(f)(n)([mk(n + 1)]))(0))

let recursive usePairs (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        usePairs(n - 1)(acc + allPairs(throughPairs(paired)(n)([(n, mk(n + 1))]))(0))

let recursive filler n acc =
    if n == 0
    then acc
    else filler(n - 1)((n, n + 1, n + 2) :: acc)

let recursive total xs =
    match xs with
        | [] -> 0
        | (a, b, c) :: rest -> a + b + c + total(rest)

let later f (n: Int) =
    (let v =
        []
        |> through(f)(n + 1)
        |> through(f)(n)
    in
        let w = filler(1000)([])
        in
            Ashes.Text.fromInt(all(v)(0)) + "-" + Ashes.Text.fromInt(total(w) % 10000))

let row f =
    Ashes.Text.fromInt(use(f)(0)(0)) + "," + Ashes.Text.fromInt(use(f)(1)(0)) + "," + Ashes.Text.fromInt(use(f)(2)(0)) + "," + Ashes.Text.fromInt(use(f)(1000)(0)) + "," + later(f)(1)

Ashes.IO.print(row(made) + ";" + row(over) + ";" + row(under) + ";" + row(same) + ";" + row(either) + ";" + row(named) + ";" + row(holding([mk(7), Name("h")])) + ";" + Ashes.Text.fromInt(usePairs(1000)(0)))
