// expect: z 1one 12 123 1one123 10228used!
// An inner match over the rest of a list returns, by arm, a closure over parts of both matches or one over
// the outer match's part alone; each is called twice, and its captures are read after 1,000 allocations.
// Beside a stored declining thunk.
let thunk f x =
    given (_u) -> f(x)

let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive joinAll acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

let noise (k: Int) =
    []
    |> build(k)
    |> joinAll("")
    |> Ashes.Text.length

let nested (n: Int) =
    match build(n)([]) with
        | c :: rest ->
            match rest with
                | d :: more ->
                    let k =
                        given (u: Unit) -> c + d + joinAll("")(more)
                    in k
                | [] ->
                    let k =
                        given (u: Unit) -> c + "one"
                    in k
        | [] ->
            given (u: Unit) -> "z"

let size (f: Unit -> Str) =
    Unit
    |> f
    |> Ashes.Text.length

let recursive loop (i: Int) (acc: Int) =
    if i == 0
    then acc
    else
        let f = nested(i % 4)
        in
            loop(i - 1)(acc + size(f) + size(f) + Ashes.Text.length(nested(i % 3)(Unit)))

let n0 = nested(0)

let n1 = nested(1)

let n2 = nested(2)

let n3 = nested(3)

let count = noise(1000)

n0(Unit) + " " + n1(Unit) + " " + n2(Unit) + " " + n3(Unit) + " " + n1(Unit) + n3(Unit) + " " + Ashes.Text.fromInt(count + loop(1000)(0)) + usedThunk(0) |> Ashes.IO.print
