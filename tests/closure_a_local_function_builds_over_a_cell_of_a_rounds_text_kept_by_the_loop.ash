// expect: used! s1/s1,s2/s2,s3/s3, s1/s1,s2/s2,s3/s3, i1/y,i2/y,i3/y, l1 - 302
// Each round of a loop puts a text into a cell and the closure a local function answers over that
// cell into its list or its state. Nothing is known of the local function where the loop calls it:
// it reads a text of the function around it, and a stored thunk beside it keeps closures of its type
// in the arena. The texts live as long as the closures, which are applied twice after the loop, with
// a longer loop between.
let thunk f x =
    given (_u) -> f(x)

let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

let show f =
    match f with
        | Some(g) -> g(Unit)
        | None -> "-"

let program (n: Int) =
    (let pad = Ashes.Text.fromInt(n)
    in
        let numbered (k: Int) = "s" + Ashes.Text.fromInt(k)
        in
            let reading (o: Maybe(Str)) =
                given (u: Unit) ->
                    match o with
                        | Some(t) -> t
                        | None -> pad
            in
                let recursive accumulated (n: Int) acc =
                    if n <= 0
                    then acc
                    else
                        let t = numbered(n)
                        in
                            let o = Some(t)
                            in
                                accumulated(n - 1)((o
                                |> reading
                                |> Some, t) :: acc)
                in
                    let recursive inline (n: Int) acc =
                        if n <= 0
                        then acc
                        else
                            let t = "i" + Ashes.Text.fromInt(n)
                            in
                                inline(n - 1)((Some(t)
                                |> reading
                                |> Some, "y") :: acc)
                    in
                        let recursive last (n: Int) (held: Maybe(Unit -> Str)) =
                            if n <= 0
                            then held
                            else
                                let t = "l" + Ashes.Text.fromInt(n)
                                in
                                    let o = Some(t)
                                    in
                                        o
                                        |> reading
                                        |> Some
                                        |> last(n - 1)
                        in
                            let recursive run xs (acc: Str) =
                                match xs with
                                    | [] -> acc
                                    | (f, s) :: rest -> run(rest)(acc + show(f) + "/" + s + ",")
                            in
                                let xs = accumulated(3)([])
                                in
                                    let ys = inline(3)([])
                                    in
                                        let z = last(5)(None)
                                        in
                                            let first = run(xs)("")
                                            in
                                                let more =
                                                    run(accumulated(40)([]))("")
                                                in
                                                    first + " " + run(xs)("") + " " + run(ys)("") + " " + show(z) + " " + show(last(0)(None)) + " " + Ashes.Text.fromInt(Ashes.Text.byteLength(more)))

Ashes.IO.print(usedThunk(0) + " " + program(1))
