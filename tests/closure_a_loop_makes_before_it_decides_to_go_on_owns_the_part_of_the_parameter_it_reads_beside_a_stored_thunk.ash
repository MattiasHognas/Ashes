// expect: used!0 4r3 5- 6q2r3p1 7b 8s2s3 | 9r3/2 | 0,2,4,2000 0,2,4,2000 | s1s2s3 1000
// A loop makes a closure over the tail it matched, and returns it or goes on. The closure was an
// arena value borrowing the loop's counted copy of the list, which the exit then kept for nobody.
// It is copied onto the counted heap with references of its own, and the list is released. `late`
// reads two parameters, one of them grown by the loop, `paired` returns the closure in a pair, and
// each is called by name and through a function that cannot name it. The closures are kept and called
// after a thousand further allocations; one reads a list its caller holds as well. Zero, one, two
// and a thousand calls. A list holds two closures of the same type a helper made over a function;
// one is called first.
let num (n: Int) = Ashes.Text.fromInt(n)

let thunk f x =
    given (u: Int) -> f(x) + num(u)

let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let shownThunk =
    match storedThunks with
        | t :: _ -> Ashes.IO.write(t(0) + " ")
        | [] -> Ashes.IO.write("none ")

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then acc
    else churn(n - 1)("c" + num(n) :: acc)

let join (xs: List(Str)) = Ashes.Text.join("")(xs)

let recursive early (xs: List(Str)) (n: Int) =
    match xs with
        | [] ->
            given (k: Int) -> num(k) + "-"
        | _ :: tail ->
            let read =
                given (k: Int) -> num(k) + join(tail)
            in
                if n == 0
                then read
                else early(tail)(n - 1)

let recursive late (xs: List(Str)) (seen: List(Str)) (n: Int) =
    match xs with
        | [] ->
            given (k: Int) -> num(k) + join(seen)
        | x :: tail ->
            let read =
                given (k: Int) -> num(k) + join(xs) + join(seen)
            in
                if n == 0
                then read
                else late(tail)(x :: seen)(n - 1)

let recursive paired (xs: List(Str)) (n: Int) =
    match xs with
        | [] ->
            (given (k: Int) -> num(k) + "-", 0)
        | x :: tail ->
            let read =
                given (k: Int) -> num(k) + join(tail)
            in
                if n == 0
                then (read, Ashes.Text.byteLength(x))
                else paired(tail)(n - 1)

let through f (xs: List(Str)) (n: Int) = f(xs)(n)

let recursive keep f (n: Int) acc =
    if n == 0
    then acc
    else keep(f)(n - 1)(f(["a", "b" + num(n % 10)])(0) :: acc)

let recursive lengths (fs: List(Int -> Str)) (acc: Int) =
    match fs with
        | [] -> acc
        | f :: tail ->
            lengths(tail)(acc + Ashes.Text.byteLength(f(1)) - 1)

let three (s: Str) = [s + num(1), s + num(2), s + num(3)]

let shared = three("s")

let first =
    early(three("r"))(1)

let second =
    early(three("r"))(5)

let third = late(["p" + num(1), "q" + num(2), "r" + num(3)])([])(1)

let fourth = through(early)(["a", "b"])(0)

let fifth = early(shared)(0)

let sixth =
    paired(three("r"))(1)

let four f =
    num(f(0)) + "," + num(f(1)) + "," + num(f(2)) + "," + num(f(1000))

let known (n: Int) =
    lengths(keep(early)(n)([]))(0)

let unknown (n: Int) =
    lengths(keep(through(early))(n)([]))(0)

let noise =
    []
    |> churn(1000)
    |> Ashes.Collection.List.length

let showPair =
    match sixth with
        | (f, n) -> f(9) + "/" + num(n)

Ashes.IO.print(first(4) + " " + second(5) + " " + third(6) + " " + fourth(7) + " " + fifth(8) + " | " + showPair + " | " + four(known) + " " + four(unknown) + " | " + join(shared) + " " + num(noise))
