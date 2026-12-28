// expect: ran t3t1,t2
// file: fixture.txt = hello
// The value of the program's last line is released at exit: an open file is closed once.

let tx i = "t" + Ashes.Text.fromInt(i)

let top = [tx(1), tx(2)]

let held = tx(3)

let show = Ashes.IO.print("ran " + held + Ashes.Text.join(",")(top))

(Ashes.IO.File.open("fixture.txt"), tx(9))
