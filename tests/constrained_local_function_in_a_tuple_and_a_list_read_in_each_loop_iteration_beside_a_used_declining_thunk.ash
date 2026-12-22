// expect: 100003000001000
// A constrained local function in a tuple value and a list value, both read in each of 100000
// loop iterations. Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive noise (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else noise(n - 1)(Ashes.Text.fromInt(n) + "zzzzzzzzzzzzzzzz" :: acc)

let run (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h
            | [] -> "none"
    in
        let pairUp x = (x + x, tag)
        in
            let p = (pairUp, 1)
            in
                let fs = [pairUp]
                in
                    let recursive go (i: Int) (acc: Int) =
                        if i == 0
                        then acc
                        else
                            let a =
                                match p with
                                    | (f, n) ->
                                        match f(n) with
                                            | (v, _) -> v
                            in
                                let b =
                                    match fs with
                                        | g :: _ ->
                                            match g(i) with
                                                | (v, _) -> v
                                        | [] -> 0
                                in go(i - 1)(acc + a + b)
                    in
                        Ashes.Text.fromInt(go(100000)(0)) + Ashes.Text.fromInt(noise(Ashes.Text.byteLength(usedThunk(0)) + 995)([])))

["ab" + Ashes.Text.fromInt(7), "cd"]
|> run
|> Ashes.IO.print
