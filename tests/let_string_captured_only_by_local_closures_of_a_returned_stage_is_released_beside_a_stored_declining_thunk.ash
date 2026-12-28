// expect: used!4s2#3pw1s4$5s4#4plit41s6$1s6$1s7$31s8$344s9#3p3s10#2p;0none,4210s1#3p,1049s2#2p,2240529s3000#2p
let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) + "-filler-filler-filler" :: acc)

let thunk f x =
    given (_u) -> f(x)

let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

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

let single (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h + "$"
            | [] -> "none"
    in
        given (x: Int) -> Ashes.Text.fromInt(x) + tag)

let wrap (f: Int -> Str) (suffix: Str) =
    given (x: Int) -> f(x) + suffix

let recursive callAll (fs: List(Int -> Str)) (total: Int) =
    match fs with
        | [] -> total
        | f :: rest ->
            callAll(rest)(total + Ashes.Text.length(f(1)) + Ashes.Text.length(f(22)))

let recursive firstOf (fs: List(Int -> Str)) =
    match fs with
        | [] -> "none"
        | f :: [] -> f(7)
        | _ :: rest -> firstOf(rest)

let src (n: Int) = ["s" + Ashes.Text.fromInt(n), "t"]

let pickWrapped (n: Int) =
    (let g =
        pair(src(n))(2)
    in
        let h = wrap(g)("w")
        in
            let k =
                n + 1
                |> src
                |> single
            in
                if n % 2 == 0
                then h
                else k)

let pickLiteral (n: Int) =
    (let g =
        pair(src(n))(3)
    in
        let s = "lit" + Ashes.Text.fromInt(n)
        in
            let h =
                given (x: Int) -> g(x) + s
            in
                let k =
                    n + 1
                    |> src
                    |> single
                in
                    if n % 2 == 0
                    then h
                    else k)

let pickOfThree (n: Int) =
    (let g =
        n
        |> src
        |> single
    in
        let h = wrap(g)("3")
        in
            let k = wrap(h)("4")
            in
                match n % 3 with
                    | 0 -> g
                    | 1 -> h
                    | _ -> k)

let pickStage (n: Int) =
    (let st =
        n
        |> src
        |> pair
    in
        let a = st(1)
        in
            let b = st(2)
            in
                if n % 2 == 0
                then a
                else b)

let recursive collect (n: Int) (acc: List(Int -> Str)) =
    if n == 0
    then acc
    else collect(n - 1)(pickWrapped(n) :: pickLiteral(n) :: pickOfThree(n) :: pickStage(n) :: acc)

let kept (n: Int) =
    (let fs = collect(n)([])
    in
        let count = churn(1000)([])
        in
            Ashes.Text.fromInt(callAll(fs)(count - 1000)) + firstOf(fs))

Ashes.IO.print(usedThunk(0) + pickWrapped(2)(1) + pickWrapped(3)(1) + pickLiteral(4)(1) + pickLiteral(5)(1) + pickOfThree(6)(1) + pickOfThree(7)(1) + pickOfThree(8)(1) + pickStage(9)(1) + pickStage(10)(1) + ";" + kept(0) + "," + kept(1) + "," + kept(2) + "," + kept(3000))
