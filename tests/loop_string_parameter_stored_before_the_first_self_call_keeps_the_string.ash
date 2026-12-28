// expect: 269465 aaka+aa12345678 7777k77+777712345679 qzzzqzzzkqzzz+qzzzqzzz12345680 wwkw+ww12345778 | 269465 aaka+aa12345678 7777k77+777712345679 qzzzqzzzkqzzz+qzzzqzzz12345680 wwkw+ww12345778
// A loop hands its string parameter to a call whose result goes to another parameter, and builds a
// new string from it. The parameter is no counted string then, and the exits lowered ahead of the
// first self-call store it in an option, a tuple and a list. Arena strings and counted ones, the
// strings used again afterwards.
let rel (root: Str) (path: Str) = "../" + path + root

let recursive some (which: Int) (roots: List(Str)) (path: Str) (relative: Str) =
    match which with
        | 0 ->
            match roots with
                | [] -> Some(path)
                | root :: rest ->
                    path
                    |> rel(root)
                    |> some(1)(rest)(path)
        | _ ->
            if Ashes.Text.length(relative) > 1000
            then None
            else some(0)(roots)(path)("")

let recursive pair (which: Int) (roots: List(Str)) (path: Str) (relative: Str) =
    match which with
        | 0 ->
            match roots with
                | [] -> (path, "k")
                | root :: rest ->
                    path
                    |> rel(root)
                    |> pair(1)(rest)(path)
        | _ ->
            if Ashes.Text.length(relative) > 1000
            then ("n", relative)
            else pair(0)(roots)(path)("")

let recursive listed (which: Int) (roots: List(Str)) (path: Str) (relative: Str) =
    match which with
        | 0 ->
            match roots with
                | [] -> [path, path]
                | root :: rest ->
                    path
                    |> rel(root)
                    |> listed(1)(rest)(path)
        | _ ->
            if Ashes.Text.length(relative) > 1000
            then [relative]
            else listed(0)(roots)(path)("")

let recursive pad (i: Int) (s: Str) =
    if i == 0
    then s
    else pad(i - 1)(s + "z")

let recursive roots (n: Int) acc =
    if n == 0
    then acc
    else roots(n - 1)("r" + Ashes.Text.fromInt(n) :: acc)

let show (n: Int) (path: Str) =
    (let before = Ashes.Text.fromInt(12345678 + n)
    in
        let a =
            match some(0)(roots(n)([]))(path)("") with
                | Some(s) -> s
                | None -> "none"
        in
            let b =
                match pair(0)(roots(n)([]))(path)("") with
                    | (s, k) -> s + k
            in
                let c =
                    ""
                    |> listed(0)(roots(n)([]))(path)
                    |> Ashes.Text.join("+")
                in a + b + c + path + before)

let recursive keep (i: Int) acc =
    if i == 0
    then acc
    else
        keep(i - 1)(show(i % 4)(Ashes.Text.fromInt(i)) :: show(i % 3)(pad(i % 5)("p")) :: acc)

let recursive total xs (acc: Int) =
    match xs with
        | [] -> acc
        | x :: rest -> total(rest)(acc + Ashes.Text.length(x))

let kept = keep(5000)([])

let line u =
    Ashes.Text.fromInt(total(kept)(0)) + " " + show(0)("a") + " " + show(1)(Ashes.Text.fromInt(77)) + " " + show(2)(pad(3)("q")) + " " + show(100)("w")

Ashes.IO.print(line(Unit) + " | " + line(Unit))
