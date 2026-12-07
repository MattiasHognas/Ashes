// expect: 300000 50 1 6 true
// A compiled pattern is a Bytes value its owner releases, and the PCRE2 region only holds scratch.
// Before, every compile left its block in a bump region that nothing reclaimed: about 230,000
// compiles exhausted it and compile answered Error for a valid pattern from then on.
import Ashes.Text.Regex
import Ashes.Collection.List
let recursive compileLoop (remaining: Int) (compiled: Int) =
    if remaining == 0
    then compiled
    else
        match Ashes.Text.Regex.compile("a" + Ashes.Text.fromInt(remaining) + "[0-9]*") with
            | Error(_) -> compileLoop(remaining - 1)(compiled)
            | Ok(_) -> compileLoop(remaining - 1)(compiled + 1)

let recursive compileMany (n: Int) acc =
    if n == 0
    then acc
    else
        match Ashes.Text.Regex.compile("x" + Ashes.Text.fromInt(n) + "y") with
            | Error(_) -> compileMany(n - 1)(acc)
            | Ok(r) -> compileMany(n - 1)(r :: acc)

let recursive churn (n: Int) (acc: Int) =
    if n == 0
    then acc
    else churn(n - 1)(acc + Ashes.Text.byteLength(Ashes.Text.fromInt(n) + "-" + Ashes.Text.fromInt(acc)) % 3)

let kept = compileMany(50)([])

let noise = churn(1000)(0)

let matched =
    kept |> Ashes.Collection.List.foldLeft(given (count) ->
        given (r) ->
            if Ashes.Text.Regex.isMatch(r)("x7y")
            then count + 1
            else count)(0)

let replaced =
    match Ashes.Text.Regex.compile("[0-9]+") with
        | Error(_) -> 0
        | Ok(r) ->
            "#"
            |> Ashes.Text.Regex.replace(r)("a1b22c333")
            |> Ashes.Text.byteLength

Ashes.IO.print(Ashes.Text.fromInt(compileLoop(300000)(0)) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(kept)) + " " + Ashes.Text.fromInt(matched) + " " + Ashes.Text.fromInt(replaced) + " " + (if noise >= 0
then "true"
else "false"))
