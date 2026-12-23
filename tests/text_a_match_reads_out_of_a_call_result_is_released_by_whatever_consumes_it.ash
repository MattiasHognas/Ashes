// expect: 2 3 2 2 4 3 4 3 2 3 2 1 8 6 0 8 2;2 3 2 2 4 2 2 3 2 3 2 1 8 6 1 8 2;5269;5x
// `match pair(n) with | (s, _) -> s` takes a reference to the text it returns, and whatever consumes
// the match releases it: a length, a concatenation, a call, a branch, a constructor, a list, another
// match, a comparison and a loop's argument. Beside them the same match over a parameter, a let and a
// record that are read again afterwards.
type Named =
    | name: Str
    | size: Int

let num (n: Int) = Ashes.Text.fromInt(n)

let pair (n: Int) = (num(n) + "x", n)

let apply f n = (f(n), 1)

let size (s: Str) = Ashes.Text.byteLength(s)

let twice (s: Str) = s + s

let same (s: Str) = s

let named (s: Str) = Named(name = s, size = 1)

let list (n: Int) = ([num(n), "b", num(n + 1)], n)

let len (xs: List(Str)) = Ashes.Collection.List.length(xs)

let builtin (n: Int) =
    Ashes.Text.byteLength(match pair(n) with
        | (s, _) -> s)

let concat (n: Int) =
    size("a" + (match apply(num)(n) with
        | (s, _) -> s) + "b")

let userCall (n: Int) =
    size(match pair(n) with
        | (s, _) -> s)

let passedOn (n: Int) =
    (match pair(n) with
        | (s, _) -> s)
    |> same
    |> size

let grown (n: Int) =
    (match pair(n) with
        | (s, _) -> s)
    |> twice
    |> size

let twoArms (n: Int) =
    Ashes.Text.byteLength(match pair(n) with
        | (_, 1) -> "one"
        | (s, _) -> s)

let branch (n: Int) =
    Ashes.Text.byteLength(if n > 1
    then
        match pair(n) with
            | (s, _) -> s
    else "none")

let field (n: Int) =
    match named(match pair(n) with
        | (s, _) -> s) with
        | Named(name, k) -> size(name) + k

let element (n: Int) =
    len([match pair(n) with
        | (s, _) -> s, "z"])

let whole (n: Int) =
    len(match list(n) with
        | (xs, _) -> xs)

let rest (n: Int) =
    len(match list(n) with
        | (_ :: tail, _) -> tail
        | _ -> [])

let scrutinee (n: Int) =
    match match list(n) with
        | (xs, _) -> xs with
        | x :: _ -> size(x)
        | [] -> 0

let ofParameter (p: (Str, Int)) =
    Ashes.Text.byteLength(match p with
        | (s, _) -> s)

let borrowed (n: Int) =
    (let p = pair(n)
    in
        ofParameter(p) + ofParameter(p) + Ashes.Text.byteLength(match p with
            | (s, _) -> s) + (match p with
            | (s, _) -> size(s)))

let ofRecord (r: Named) =
    Ashes.Text.byteLength(match r with
        | Named(name, _) -> name)

let records (n: Int) =
    (let r = named(num(n) + "r")
    in ofRecord(r) + ofRecord(r) + size(r.name))

let compared (n: Int) =
    if (match pair(n) with
        | (s, _) -> s) == "3x"
    then 1
    else 0

let recursive walk (xs: List((Str, Int))) (acc: Int) =
    match xs with
        | [] -> acc
        | p :: tail ->
            walk(tail)(acc + Ashes.Text.byteLength(match p with
                | (s, _) -> s) + ofParameter(p))

let recursive loop (state: (Str, Int)) (n: Int) =
    if n == 0
    then
        Ashes.Text.byteLength(match state with
            | (s, _) -> s)
    else
        loop((match state with
            | (s, k) -> num(k) + "s", n))(n - 1 + Ashes.Text.byteLength(match state with
            | (s, _) -> s) * 0)

let all (n: Int) =
    [builtin(n), concat(n), userCall(n), passedOn(n), grown(n), twoArms(n), branch(n), field(n), element(n), whole(n), rest(n), scrutinee(n), borrowed(n), records(n), compared(n), walk([pair(n), pair(n + 1)])(0), loop(pair(n))(n)]

let recursive repeat (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        repeat(n - 1)(acc + Ashes.Collection.List.foldLeft(given (a) ->
            given (b) -> a + b)(0)(all(n % 9)))

let shown (xs: List(Int)) =
    xs
    |> Ashes.Collection.List.map(num)
    |> Ashes.Text.join(" ")

Ashes.IO.print(shown(all(1)) + ";" + shown(all(3)) + ";" + num(repeat(100)(0)) + ";" + (match pair(5) with
    | (s, _) -> s))
