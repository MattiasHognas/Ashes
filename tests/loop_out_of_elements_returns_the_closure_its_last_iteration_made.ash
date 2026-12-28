// expect: s7 b27 7 7 b7;8000;c49;1000
// The loop makes its closure before it decides to go on, and the arm for an empty list returns the
// closure it was handed, which it owns from the second iteration on. Loops over 0 to 3 elements and
// 100,000, 1,000 loops of three called once each, and one closure called again after 1,000 further
// allocations.
let num (n: Int) = Ashes.Text.fromInt(n)

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)("filler" + num(n) :: acc)

let recursive walk (names: List(Str)) (f: Int -> Str) (i: Int) =
    match names with
        | [] -> f
        | _ :: rest ->
            let g =
                given (k: Int) -> Ashes.Text.join(",")(rest) + num(k)
            in
                if i == 0
                then g
                else walk(rest)(g)(i - 1)

let start (names: List(Str)) (i: Int) =
    walk(names)(given (k: Int) -> "s" + num(k))(i)

let recursive long (n: Int) (acc: List(Str)) =
    if n == 0
    then acc
    else long(n - 1)("b" :: acc)

let recursive repeat (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        repeat(n - 1)(acc + Ashes.Text.byteLength(start(["a" + num(n), "b" + num(n), "c" + num(n)])(5)(77)) * 4)

let kept = start(["b" + num(3), "c" + num(4)])(0)

let shown =
    start([])(3)(7) + " " + start(["a" + num(1), "b" + num(2)])(0)(7) + " " + start(["a" + num(1), "b" + num(2)])(5)(7) + " " + start(long(100000)([]))(200000)(7) + " " + start(long(100000)([]))(99998)(7)

let total = repeat(1000)(0)

let noise = churn(1000)([])

Ashes.IO.print(shown + ";" + num(total) + ";" + kept(9) + ";" + num(noise))
